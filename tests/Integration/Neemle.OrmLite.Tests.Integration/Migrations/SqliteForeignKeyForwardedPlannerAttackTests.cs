// Provenance (ORML-278, FULL, round 1): reviewer-authored test source, placed unchanged except this header and the Skip
// constant with its use. HELD (section 803.8) and allow-listed in tests/integration-allowlist.txt: the migration runner validates
// through the provider's own planner, so a decorator that states AlterConstraint as None but forwards its Planner still runs the
// operation, a defect of the parent too (MigrationRunner, SqliteMigrationPlanner); ORML-381 owes the runner-side validation.
using System.Data.Common;
using Microsoft.Data.Sqlite;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Sqlite;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

public sealed class SqliteForeignKeyForwardedPlannerAttackTests
{
    private const string Held = "HELD (section 803.8): ORML-381 owes a migration runner that refuses an operation the given provider states "
        + "as unsupported even when its forwarded planner would run it (ORML-278 FULL round 1, finding L5).";

    [Theory(Skip = Held)]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task Forwarding_a_planner_cannot_bypass_the_outer_capabilities(int form)
    {
        using var files = new SqliteFiles();
        var path = files.Path("forwarded-planner.db");
        var options = new OrmLiteOptions
        {
            Provider = "sqlite",
            Path = path,
            Pooling = false,
            BusyTimeoutSeconds = 5
        };

        await using var source =
            SqliteProviderFactory.Instance.CreateDataSource(options, DbLaneKind.Request);
        var inner = SqliteProviderFactory.Instance.CreateProvider(options);
        var provider = new WithoutAlterConstraint(inner);

        var builder = new MigrationBuilder(provider);
        builder
            .CreateTable("parent", t => t.Column("id", ColumnType.Int64, false, true))
            .CreateTable("child", t => t
                .Column("id", ColumnType.Int64, false, true)
                .Column("parent_id", ColumnType.Int64));

        switch (form)
        {
            case 0:
                builder.AddForeignKey("fk", "child", "parent_id", "parent", "id");
                break;
            case 1:
                builder.AddForeignKey(
                    "fk", "child", "parent_id", "parent", "id",
                    ReferentialAction.Cascade);
                break;
            case 2:
                builder.AddForeignKey(
                    "fk", "child", new[] { "parent_id" }, "parent", new[] { "id" },
                    ReferentialAction.SetNull, ReferentialAction.Cascade);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(form));
        }

        var operation = builder.Nodes[builder.Nodes.Count - 1];
        var direct = Assert.Throws<CapabilityNotSupportedException>(
            () => DdlCompiler.Validate(operation, provider));
        Assert.Equal(Capability.AlterConstraint, direct.Capability);

        var error = await Record.ExceptionAsync(
            () => MigrationRunner.ApplyAsync(source, provider, builder.Nodes));

        await using var connection =
            new SqliteConnection("Data Source=" + path + ";Pooling=False");
        await connection.OpenAsync();

        var keys = await inner.CreateCatalog(connection).ForeignKeysAsync("child");
        var tableCount = Convert.ToInt64(await SqliteFiles.ScalarAsync(
            connection,
            "SELECT count(*) FROM sqlite_schema "
            + "WHERE type = 'table' AND name IN ('parent', 'child')"));

        Assert.True(
            error is CapabilityNotSupportedException,
            "Expected capability refusal; got "
            + (error?.GetType().Name ?? "successful apply")
            + $"; tables={tableCount}, installed child keys={keys.Count}.");

        var refusal = Assert.IsType<CapabilityNotSupportedException>(error);
        Assert.Equal(provider.Id, refusal.Provider);
        Assert.Equal("AddForeignKey", refusal.Node);
        Assert.Equal(Capability.AlterConstraint, refusal.Capability);
        Assert.Equal(0, provider.StampCalls);
        Assert.Equal(0L, tableCount);
        Assert.Empty(keys);
    }

    private sealed class WithoutAlterConstraint(ISqlProvider inner) : ISqlProvider
    {
        public int StampCalls { get; private set; }

        public string Id => "sqlite-without-alter-constraint";

        public CapabilitySet Capabilities =>
            inner.Capabilities.With(Capability.AlterConstraint, Support.None);

        public IMigrationPlanner? Planner => inner.Planner;

        public ISerializer CreateSerializer() => inner.CreateSerializer();

        public Node Lower(Node tree) => inner.Lower(tree);

        public ISchemaCatalog CreateCatalog(
            DbConnection connection, DbTransaction? transaction = null) =>
            inner.CreateCatalog(connection, transaction);

        public Task StampActorAsync(
            DbConnection connection, DbActorValue actor, CancellationToken ct)
        {
            StampCalls++;
            return inner.StampActorAsync(connection, actor, ct);
        }

        public ValueTask<ProviderTransaction> BeginTransactionAsync(
            DbConnection connection, DbDataSource source, CancellationToken ct = default) =>
            inner.BeginTransactionAsync(connection, source, ct);
    }
}
