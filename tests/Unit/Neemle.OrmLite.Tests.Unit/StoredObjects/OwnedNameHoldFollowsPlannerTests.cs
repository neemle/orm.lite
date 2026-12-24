using System.Data.Common;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.StoredObjects;

// ORML-434 (F10 verifier delta 2). The runner holds the operations to the owned names of the provider it was handed
// when that provider hands out a planner of its own, and it decides that from the planner it resolved ONCE for the
// call, not from a second read of the getter. A provider whose Planner getter answers differently on its second read
// (a planner and then null, or null and then a planner) must be refused the names of the id it reports through
// ApplyAsync, RevertAsync and a run, and the getter must be read exactly once per call.
public sealed class OwnedNameHoldFollowsPlannerTests
{
    private const string Sqlite = "sqlite";

    // Reports sqlite, forwards the PostgreSQL provider's facts and serializer, and answers the Planner getter with the
    // PostgreSQL planner on the read the flag names and with null on every other read. Counts the reads.
    private sealed class Flicker(bool plannerFirst) : ISqlProvider
    {
        public int Reads { get; private set; }

        public string Id => Sqlite;

        public CapabilitySet Capabilities => PostgresProvider.Instance.Capabilities;

        public IMigrationPlanner? Planner => ++Reads == 1 == plannerFirst ? PostgresProvider.Instance.Planner : null;

        public ISerializer CreateSerializer() => PostgresProvider.Instance.CreateSerializer();

        public Node Lower(Node tree) => PostgresProvider.Instance.Lower(tree);
    }

    private static Task Call(string method, DriverSource source, ISqlProvider provider, Node drop) => method switch
    {
        "apply" => MigrationRunner.ApplyAsync(source, provider, [drop]),
        "revert" => MigrationRunner.RevertAsync(source, provider, MigrationContribution.Of(
            "0001_revert", Reversibility.Reversible,
            [new CreateTable("scratch", [new ColumnDef("id", new TypeRef(ColumnType.Uuid), false, true)])],
            down: b => b.Add(drop))),
        "run" => MigrationRunner.RunAsync(
            source, provider, [MigrationContribution.Of("0001_run", Reversibility.Irreversible, [drop])]),
        _ => throw new ArgumentOutOfRangeException(nameof(method)),
    };

    [Theory(DisplayName = "the hold follows the planner the call resolved once: a Planner getter that answers a "
        + "planner and then null, or null and then a planner, is refused the names of its id and is read once")]
    [InlineData("apply", true)]
    [InlineData("apply", false)]
    [InlineData("revert", true)]
    [InlineData("revert", false)]
    [InlineData("run", true)]
    [InlineData("run", false)]
    public async Task The_hold_follows_the_planner_the_call_resolved(string method, bool plannerFirst)
    {
        var log = new DriverLog();
        var provider = new Flicker(plannerFirst);
        var drop = new DropConstraint("orm_object_markers", "pk");

        var refusal = await Assert.ThrowsAsync<LibraryOwnedObjectException>(
            () => Call(method, new DriverSource("Host=fake", log), provider, drop));

        Assert.Equal(
            (Sqlite, LibraryOwnedObjectException.TableKind, "orm_object_markers"),
            (refusal.Provider, refusal.Kind, refusal.Name));
        Assert.Equal(1, provider.Reads);
        Assert.DoesNotContain(log.Commands, command => command.Contains("DROP", StringComparison.OrdinalIgnoreCase));
    }
}
