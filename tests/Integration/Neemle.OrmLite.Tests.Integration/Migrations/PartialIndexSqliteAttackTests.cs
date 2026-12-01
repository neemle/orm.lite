// Provenance (ORML-279, FULL, round 1): reviewer-authored, placed unchanged except this header and the Skip constant with
// its use. Both tests are HELD (section 803.8) and allow-listed in tests/integration-allowlist.txt: they cover defects in
// code this item does not touch, routed to ORML-353 (D1: SqliteReconcile.cs Canonical collapses literal contents;
// D2: StandardSerializer.cs writes bare true/false that SQLite can resolve to columns).
using System;
using System.Data.Common;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Neemle.OrmLite;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Sqlite;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

public sealed class PartialIndexSqliteAttackTests
{
    private const string HeldReconcile = "HELD (section 803.8): ORML-353 owes a SQLite reconcile that keeps the "
        + "contents of a quoted literal (ORML-279 FULL round 1, finding F1, D1).";

    private const string HeldBoolean = "HELD (section 803.8): ORML-353 owes a SQLite flag literal that cannot "
        + "resolve to a column named true or false (ORML-279 FULL round 1, finding F5, D2).";

    [Theory(Skip = HeldReconcile)]
    [InlineData("a  b", "a b")]
    [InlineData("a\nb", "a b")]
    [InlineData("a IF NOT EXISTS b", "a b")]
    public async Task Reconciliation_must_replace_a_different_literal(
        string oldValue, string newValue)
    {
        using var files = new SqliteFiles();
        var options = new OrmLiteOptions
        {
            Provider = "sqlite",
            Path = files.Path("reconcile.db")
        };

        await using var source =
            SqliteProviderFactory.Instance.CreateDataSource(
                options, DbLaneKind.Request);
        var provider = SqliteProviderFactory.Instance.CreateProvider(options);

        var initial = new MigrationBuilder(provider)
            .CreateTable("members", t => t
                .Column("email", ColumnType.Text, false)
                .Column("status", ColumnType.Text, false))
            .CreateUniqueIndex(
                "uq", "members", new[] { "email" },
                IndexCondition.Of("status", IndexFilterOp.Equal, oldValue));

        var first = MigrationContribution.Of(
            "0001_initial", Reversibility.Reversible, initial.Nodes);

        await MigrationRunner.RunAsync(source, provider, new[] { first });

        var desired = new MigrationBuilder(provider).CreateUniqueIndex(
            "uq", "members", new[] { "email" },
            IndexCondition.Of("status", IndexFilterOp.Equal, newValue));

        var create = Assert.IsType<CreateIndex>(Assert.Single(desired.Nodes));
        var reconcile = new ReconcileIndex(
            create,
            NodeList.Of(new Node[]
            {
                new ColumnRef("email"),
                new ColumnRef("status")
            }));

        var second = MigrationContribution.Of(
            "0002_reconcile", Reversibility.Irreversible,
            new Node[] { reconcile });

        await MigrationRunner.RunAsync(
            source, provider, new[] { first, second });

        await using var connection = await source.OpenConnectionAsync();
        await InsertStatusAsync(connection, newValue);

        // These rows belong to the NEW filter and must be unique.
        // Retaining the old index incorrectly permits this duplicate.
        var error = await Assert.ThrowsAsync<SqliteException>(
            () => InsertStatusAsync(connection, newValue));

        Assert.Equal(19, error.SqliteErrorCode);
        Assert.Equal(2067, error.SqliteExtendedErrorCode);
    }

    [Theory(Skip = HeldBoolean)]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Boolean_filter_value_is_not_a_column_reference(
        bool wanted)
    {
        using var files = new SqliteFiles();
        var options = new OrmLiteOptions
        {
            Provider = "sqlite",
            Path = files.Path("boolean.db")
        };

        await using var source =
            SqliteProviderFactory.Instance.CreateDataSource(
                options, DbLaneKind.Request);
        var provider = SqliteProviderFactory.Instance.CreateProvider(options);

        var builder = new MigrationBuilder(provider)
            .CreateTable("members", t => t
                .Column("email", ColumnType.Text, false)
                .Column("active", ColumnType.Bool, false)
                .Column("true", ColumnType.Bool, false)
                .Column("false", ColumnType.Bool, false))
            .CreateUniqueIndex(
                "uq", "members", new[] { "email" },
                IndexCondition.Of("active", IndexFilterOp.Equal, wanted));

        var migration = MigrationContribution.Of(
            "0001_boolean", Reversibility.Reversible, builder.Nodes);

        await MigrationRunner.RunAsync(
            source, provider, new[] { migration });

        await using var connection = await source.OpenConnectionAsync();
        await InsertFlagAsync(connection, wanted);

        // active equals the requested constant. Columns named true/false
        // deliberately contain the opposite value.
        var error = await Assert.ThrowsAsync<SqliteException>(
            () => InsertFlagAsync(connection, wanted));

        Assert.Equal(19, error.SqliteErrorCode);
        Assert.Equal(2067, error.SqliteExtendedErrorCode);
    }

    private static async Task InsertStatusAsync(
        DbConnection connection, string status)
    {
        await using var command = connection.CreateCommand();
        command.CommandText =
            "INSERT INTO members (email, status) VALUES ('same', @status)";

        var parameter = command.CreateParameter();
        parameter.ParameterName = "@status";
        parameter.Value = status;
        command.Parameters.Add(parameter);

        await command.ExecuteNonQueryAsync();
    }

    private static async Task InsertFlagAsync(
        DbConnection connection, bool active)
    {
        await using var command = connection.CreateCommand();
        command.CommandText =
            "INSERT INTO members (email, active, \"true\", \"false\") " +
            "VALUES ('same', @active, 0, 1)";

        var parameter = command.CreateParameter();
        parameter.ParameterName = "@active";
        parameter.Value = active ? 1 : 0;
        command.Parameters.Add(parameter);

        await command.ExecuteNonQueryAsync();
    }
}
