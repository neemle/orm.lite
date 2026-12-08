using System.Data.Common;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// ORML-381 on the Unit tier: the migration runner holds an operation to the capabilities of the provider it was GIVEN,
// right after that provider's planner has validated it. A decorator that states AlterConstraint as None and forwards
// the planner of a provider that holds it (the planner validates against the provider it captured) is refused by name
// on apply, run and revert, for every operation that requires the capability, before a connection is opened (apply,
// revert) or before the first statement of a unit (run). The check is the capability rule alone: nothing else of
// DdlCompiler.Validate is imposed. The order is pinned by MigrationRunnerArgumentOrderTests.
public sealed class MigrationRunnerCapabilityTests
{
    private const string DecoratorId = "decorated";

    private const string HistoryInsert = "INSERT INTO \"schema_migrations\"";

    // Forwards everything, the Planner included, except the capability it states as None.
    private sealed class Decorator(ISqlProvider inner, string id = DecoratorId) : ISqlProvider
    {
        public int StampCalls { get; private set; }

        public string Id => id;

        public CapabilitySet Capabilities => inner.Capabilities.With(Capability.AlterConstraint, Support.None);

        public IMigrationPlanner? Planner => inner.Planner;

        public ISerializer CreateSerializer() => inner.CreateSerializer();

        public Node Lower(Node tree) => inner.Lower(tree);

        public Task StampActorAsync(DbConnection connection, DbActorValue actor, CancellationToken ct)
        {
            StampCalls++;
            return Task.CompletedTask;
        }
    }

    private static NodeList Columns(params string[] names) => NodeList.Of(names.Select(n => (Node)new ColumnRef(n)));

    public static TheoryData<string, Node> Operations() => new()
    {
        { "AddForeignKey", new AddForeignKey("fk", "child", Columns("a"), "parent", Columns("id")) },
        { "DropForeignKey", new DropForeignKey("fk", "child") },
        {
            "ConvertForeignKeyAction",
            new ConvertForeignKeyAction(
                "child", "fk", Columns("a"), "parent", Columns("id"),
                ReferentialAction.Cascade, ReferentialAction.NoAction, ReferentialAction.NoAction)
        },
    };

    private static void AssertRefused(CapabilityNotSupportedException refusal, string node)
    {
        Assert.Equal(DecoratorId, refusal.Provider);
        Assert.Equal(node, refusal.Node);
        Assert.Equal(Capability.AlterConstraint, refusal.Capability);
    }

    [Theory(DisplayName =
        "apply refuses what the given provider states as unsupported even when its forwarded planner would run it")]
    [MemberData(nameof(Operations))]
    public async Task Apply_refuses_before_the_connection(string node, Node operation)
    {
        foreach (var inner in new ISqlProvider[] { PostgresProvider.Instance, SqliteProvider.Instance })
        {
            var provider = new Decorator(inner);
            var log = new DriverLog();
            await using var source = new DriverSource("Host=fake", log);

            var refusal = await Assert.ThrowsAsync<CapabilityNotSupportedException>(
                () => MigrationRunner.ApplyAsync(source, provider, [operation]));

            AssertRefused(refusal, node);
            Assert.True(log.Opens == 0 && log.Created == 0 && provider.StampCalls == 0, node + " on " + inner.Id);
            Assert.Empty(log.Commands);
        }
    }

    [Theory(DisplayName = "revert refuses the operations of its Down by the same rule, before a connection opens")]
    [MemberData(nameof(Operations))]
    public async Task Revert_refuses_before_the_connection(string node, Node operation)
    {
        var provider = new Decorator(PostgresProvider.Instance);
        var log = new DriverLog();
        await using var source = new DriverSource("Host=fake", log);
        var migration = MigrationContribution.Of(
            "0100_keys", Reversibility.Reversible, [new DropTable("child")], down: b => b.Add(operation));

        var refusal = await Assert.ThrowsAsync<CapabilityNotSupportedException>(
            () => MigrationRunner.RevertAsync(source, provider, migration));

        AssertRefused(refusal, node);
        Assert.True(log.Opens == 0 && provider.StampCalls == 0, node);
        Assert.Empty(log.Commands);
    }

    [Theory(DisplayName =
        "a run refuses a pending migration at its validation: no statement of its unit, no history row")]
    [MemberData(nameof(Operations))]
    public async Task Run_refuses_before_the_first_unit(string node, Node operation)
    {
        var provider = new Decorator(PostgresProvider.Instance);
        var log = new UnitLog();
        await using var source = new UnitSource(log);
        var migration = MigrationContribution.Of("0100_keys", Reversibility.Reversible, [operation]);

        var refusal = await Assert.ThrowsAsync<CapabilityNotSupportedException>(
            () => MigrationRunner.RunAsync(source, provider, [migration]));

        AssertRefused(refusal, node);
        Assert.DoesNotContain(log.Lines, line => line.Contains("FOREIGN KEY", StringComparison.Ordinal));
        Assert.DoesNotContain(log.Lines, line => line.Contains(HistoryInsert, StringComparison.Ordinal));
    }

    [Fact(DisplayName = "a run refuses before it applies any pending migration, the earlier ones included")]
    public async Task Run_applies_nothing_of_a_batch_with_a_refused_migration()
    {
        var provider = new Decorator(PostgresProvider.Instance);
        var log = new UnitLog();
        await using var source = new UnitSource(log);
        var first = MigrationContribution.Of("0100_table", Reversibility.Reversible, [new DropTable("child")]);
        var second = MigrationContribution.Of(
            "0200_key", Reversibility.Reversible, [new DropForeignKey("fk", "child")]);

        await Assert.ThrowsAsync<CapabilityNotSupportedException>(
            () => MigrationRunner.RunAsync(source, provider, [first, second]));

        Assert.DoesNotContain(log.Lines, line => line.Contains("DROP TABLE", StringComparison.Ordinal));
        Assert.DoesNotContain(log.Lines, line => line.Contains(HistoryInsert, StringComparison.Ordinal));
    }

    [Fact(DisplayName =
        "a run holds only the pending migrations to the capability rule: an applied one is not rendered")]
    public async Task Run_does_not_render_an_applied_migration()
    {
        var provider = new Decorator(PostgresProvider.Instance);
        var log = new UnitLog();
        log.Applied.Add("0100_applied");
        await using var source = new UnitSource(log);
        var renderings = 0;
        var applied = MigrationContribution.Of(
            "0100_applied", Reversibility.Reversible, [new DropForeignKey("fk", "child")]) with
        {
            Nodes = _ =>
            {
                renderings++;
                return [new DropForeignKey("fk", "child")];
            },
        };
        var pending = MigrationContribution.Of("0200_pending", Reversibility.Reversible, [new DropTable("child")]);

        await MigrationRunner.RunAsync(source, provider, [applied, pending]);

        Assert.Equal(0, renderings);
        Assert.Contains(log.Lines, line => line.Contains("DROP TABLE", StringComparison.Ordinal));
    }

    [Fact(DisplayName = "an operation that needs no capability the provider lacks keeps running on the decorator")]
    public async Task A_decorator_that_states_the_capability_keeps_running()
    {
        var provider = new Decorator(PostgresProvider.Instance);
        var log = new DriverLog();
        await using var source = new DriverSource("Host=fake", log);

        await MigrationRunner.ApplyAsync(source, provider, [new DropTable("child")]);

        Assert.Equal(1, log.Opens);
        Assert.Equal(1, provider.StampCalls);
        Assert.Contains(log.Commands, c => c.Contains("DROP TABLE", StringComparison.Ordinal));
    }

    [Fact(DisplayName =
        "only the capabilities are imposed: a statement scoped to the forwarded provider keeps running")]
    public async Task Raw_sql_of_the_forwarded_provider_keeps_running()
    {
        var provider = new Decorator(PostgresProvider.Instance);
        var log = new DriverLog();
        await using var source = new DriverSource("Host=fake", log);
        var raw = new RawSql(PostgresProvider.Instance.Id, "SELECT 1");

        Assert.Throws<InvalidOperationException>(() => DdlCompiler.Validate(raw, provider));
        await MigrationRunner.ApplyAsync(source, provider, [raw]);

        Assert.Contains(log.Commands, c => c.Contains("SELECT 1", StringComparison.Ordinal));
    }

    [Theory(DisplayName = "both shipped providers hold the capability: nothing of the operations is refused")]
    [MemberData(nameof(Operations))]
    public void The_shipped_providers_are_not_refused(string node, Node operation)
    {
        Assert.Equal(node, operation.Name);
        foreach (var provider in new ISqlProvider[] { PostgresProvider.Instance, SqliteProvider.Instance })
            DdlCompiler.RequireCapabilities([operation], provider);
    }

    [Fact(DisplayName = "the list form walks the children: an operation inside a script is refused too")]
    public void The_list_form_reaches_a_nested_operation()
    {
        var script = new Script(NodeList.Of([new DropForeignKey("fk", "child")]));

        var provider = new Decorator(PostgresProvider.Instance);

        var refusal = Assert.Throws<CapabilityNotSupportedException>(
            () => DdlCompiler.RequireCapabilities([new DropTable("t"), script], provider));

        AssertRefused(refusal, "DropForeignKey");
    }

    [Fact(DisplayName = "the refusal of an index names the table and the index, whether bare or reconciled")]
    public void An_index_refusal_keeps_its_table_and_hint()
    {
        var create = new CreateIndex("ix", "t", NodeList.Of([new ColumnRef("a")]))
        {
            Method = IndexMethod.Inverted(InvertedOperatorClass.JsonPathContainment),
        };
        var reconcile = new ReconcileIndex(create, NodeList.Of([new ColumnRef("a")]));

        foreach (var node in new Node[] { create, reconcile })
        {
            var refusal = Assert.Throws<CapabilityNotSupportedException>(
                () => DdlCompiler.RequireCapabilities([node], SqliteProvider.Instance));

            Assert.Equal(
                ("t", "Index 'ix'.", Capability.InvertedIndex), (refusal.Table, refusal.Hint, refusal.Capability));
        }
    }
}
