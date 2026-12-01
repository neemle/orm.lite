// §803 reviewer test of ORML-288 (FULL, round 2), admitted as written; the only edits are this header and the Skip.
// Provenance: item ORML-288, pass FULL, round 2. HELD (§803.8): ORML-407; allow-listed in tests/unit-allowlist.txt.
// Witness: with no Planner the runner used StatementPlanner, no refusal was raised and the DROP TRIGGER of row_history_u reached the driver.
using System.Data.Common;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;

namespace Neemle.OrmLite.Tests.Unit.StoredObjects;

// Forwards everything except Planner. ISqlProvider.Planner defaults to null, so MigrationRunner uses StatementPlanner,
// whose Validate has no owned-name refusal.
internal sealed class PlannerlessPostgres : ISqlProvider
{
    private readonly ISqlProvider _inner = PostgresProvider.Instance;

    public string Id => _inner.Id;

    public CapabilitySet Capabilities => _inner.Capabilities;

    public ISerializer CreateSerializer() => _inner.CreateSerializer();

    public Node Lower(Node tree) => _inner.Lower(tree);

    // Stubbed: the stamp is not what this test is about.
    public Task StampActorAsync(DbConnection connection, DbActorValue actor, CancellationToken ct) => Task.CompletedTask;
}

public sealed class PlannerlessProviderRefusalTests
{
    private const string Held = "HELD (§803.8): ORML-407 owes the owned-name refusal for a provider that does not forward Planner.";

    [Fact(Skip = Held, DisplayName = "a provider that does not forward Planner still refuses to drop a row history trigger, before it opens a connection")]
    public async Task Owned_trigger_drop_is_refused_without_a_planner()
    {
        var log = new DriverLog();
        var source = new DriverSource("Host=fake", log);
        var operations = new Node[] { new DropTrigger("orders", "row_history_u") };

        await Assert.ThrowsAsync<LibraryOwnedObjectException>(() =>
            MigrationRunner.ApplyAsync(source, new PlannerlessPostgres(), operations));
        Assert.Equal(0, log.Opens);
        Assert.DoesNotContain(log.Commands, c => c.Contains("row_history_u", StringComparison.Ordinal));
    }
}
