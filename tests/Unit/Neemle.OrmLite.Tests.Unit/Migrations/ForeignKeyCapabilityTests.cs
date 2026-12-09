using System.Data.Common;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// ORML-278 on the Unit tier: the AddForeignKey node requires AlterConstraint. A provider that holds it as None refuses
// the operation by name before any statement of the unit, whichever of the three members built it; both shipped
// providers hold it and accept.
public sealed class ForeignKeyCapabilityTests
{
    // PostgreSQL as it renders, with AlterConstraint taken away and no planner of its own, so the runner's default runs.
    private sealed class NoConstraintProvider : ISqlProvider
    {
        private readonly ISqlProvider _inner = PostgresProvider.Instance;

        public string Id => "bare";

        public CapabilitySet Capabilities => _inner.Capabilities.With(Capability.AlterConstraint, Support.None);

        public ISerializer CreateSerializer() => _inner.CreateSerializer();

        public Node Lower(Node tree) => _inner.Lower(tree);

        public Task StampActorAsync(DbConnection connection, DbActorValue actor, CancellationToken ct) => Task.CompletedTask;
    }

    private static readonly NoConstraintProvider Bare = new();

    public static TheoryData<string, Action<MigrationBuilder>> Forms() => new()
    {
        { "the five-string member", b => b.AddForeignKey("fk", "child", "a", "parent", "id") },
        { "the single-column member with actions", b => b.AddForeignKeyWithActions("fk", "child", "a", "parent", "id", ReferentialAction.Cascade, ReferentialAction.Restrict) },
        { "the column-list member", b => b.AddCompositeForeignKey("fk", "child", ["a", "b"], "parent", ["x", "y"], ReferentialAction.SetNull) },
    };

    private static Node Built(Action<MigrationBuilder> form)
    {
        var builder = new MigrationBuilder(PostgresProvider.Instance);
        form(builder);
        return Assert.Single(builder.Nodes);
    }

    private static void AssertRefused(CapabilityNotSupportedException refusal, string form)
    {
        Assert.True(refusal.Capability == Capability.AlterConstraint, form);
        Assert.Equal("bare", refusal.Provider);
        Assert.Equal("AddForeignKey", refusal.Node);
        Assert.Contains("AlterConstraint", refusal.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the node names AlterConstraint as the one capability it requires")]
    public void The_node_requires_alter_constraint() =>
        Assert.Equal([Capability.AlterConstraint], Built(b => b.AddForeignKey("fk", "child", "a", "parent", "id")).Requires());

    [Theory(DisplayName = "a provider without AlterConstraint refuses validation and compilation of every form by name")]
    [MemberData(nameof(Forms))]
    public void Validate_and_compile_refuse(string form, Action<MigrationBuilder> build)
    {
        var node = Built(build);

        AssertRefused(Assert.Throws<CapabilityNotSupportedException>(() => DdlCompiler.Validate(node, Bare)), form);
        AssertRefused(Assert.Throws<CapabilityNotSupportedException>(() => DdlCompiler.Compile(node, Bare)), form);
        AssertRefused(Assert.Throws<CapabilityNotSupportedException>(() => DdlCompiler.Render([node], Bare)), form);
    }

    [Theory(DisplayName = "applying the operation to a provider without AlterConstraint is refused before the connection is touched")]
    [MemberData(nameof(Forms))]
    public async Task Apply_issues_no_command(string form, Action<MigrationBuilder> build)
    {
        var log = new UnitLog();
        await using var source = new UnitSource(log);

        var refusal = await Assert.ThrowsAsync<CapabilityNotSupportedException>(
            () => MigrationRunner.ApplyAsync(source, Bare, [Built(build)]));

        AssertRefused(refusal, form);
        Assert.Empty(log.Lines);
    }

    [Theory(DisplayName = "a migration run refuses the operation before its unit begins: no statement of the migration, no history row")]
    [MemberData(nameof(Forms))]
    public async Task A_run_begins_no_unit(string form, Action<MigrationBuilder> build)
    {
        var log = new UnitLog();
        await using var source = new UnitSource(log);
        var migration = MigrationContribution.Of(
            "0100_keys", Reversibility.Reversible, [Built(build)]);

        var refusal = await Assert.ThrowsAsync<CapabilityNotSupportedException>(
            () => MigrationRunner.RunAsync(source, Bare, [migration]));

        AssertRefused(refusal, form);
        Assert.DoesNotContain(log.Commands, c => c.Text.Contains("FOREIGN KEY", StringComparison.Ordinal));
        Assert.DoesNotContain(log.Commands, c => c.Text.Contains("INSERT INTO \"schema_migrations\"", StringComparison.Ordinal));
    }

    [Theory(DisplayName = "both shipped providers accept every form")]
    [MemberData(nameof(Forms))]
    public void The_shipped_providers_accept(string form, Action<MigrationBuilder> build)
    {
        var node = Built(build);

        DdlCompiler.Validate(node, PostgresProvider.Instance);
        DdlCompiler.Validate(node, SqliteProvider.Instance);
        Assert.True(DdlCompiler.Compile(node, PostgresProvider.Instance).Count == 1, form);
    }
}
