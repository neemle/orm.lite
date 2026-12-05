// Provenance (ORML-381, section 803 FULL, round 1, finding F10-B3): reviewer-authored test source, placed unchanged
// except this header, the wrapping of three lines to the 120-character limit and the HistoryInsert constant.
using System.Data.Common;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// ORML-381: every pending migration is held to the capabilities of the provider the run was GIVEN, not only the last
// one. The forwarded planner validates against the provider it was built for, so only the runner's own check refuses.
public sealed class MigrationRunnerPendingOrderTests
{
    private const string HistoryInsert = "INSERT INTO \"schema_migrations\"";

    private sealed class Decorator(ISqlProvider inner) : ISqlProvider
    {
        public string Id => "decorated";

        public CapabilitySet Capabilities => inner.Capabilities.With(Capability.AlterConstraint, Support.None);

        public IMigrationPlanner? Planner => inner.Planner;

        public ISerializer CreateSerializer() => inner.CreateSerializer();

        public Node Lower(Node tree) => inner.Lower(tree);

        public Task StampActorAsync(DbConnection connection, DbActorValue actor, CancellationToken ct) =>
            Task.CompletedTask;
    }

    [Fact(DisplayName = "a run refuses the first pending migration whose capability the given provider states as None")]
    public async Task The_first_pending_migration_is_held_to_the_capability()
    {
        var log = new UnitLog();
        await using var source = new UnitSource(log);
        var provider = new Decorator(PostgresProvider.Instance);
        var first = MigrationContribution.Of(
            "0100_key", Reversibility.Irreversible, [new DropForeignKey("fk", "child")]);
        var second = MigrationContribution.Of(
            "0200_table", Reversibility.Irreversible, [new DropTable("child")]);

        var refusal = await Assert.ThrowsAsync<CapabilityNotSupportedException>(() =>
            MigrationRunner.RunAsync(source, provider, [first, second]));

        Assert.Equal(
            ("decorated", "DropForeignKey", Capability.AlterConstraint),
            (refusal.Provider, refusal.Node, refusal.Capability));
        Assert.DoesNotContain(log.Lines, line => line.Contains("DROP TABLE", StringComparison.Ordinal));
        Assert.DoesNotContain(log.Lines, line => line.Contains(HistoryInsert, StringComparison.Ordinal));
    }
}
