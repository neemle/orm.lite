// §803 reviewer test of ORML-434 (FULL, round 1, F10-M3), admitted as written; the only edit is this header.
// Provenance: item ORML-434, pass FULL, round 1. The owned-name rule asks the serializer of a provider whose id it
// does not know; a serializer that cannot be made is not swallowed, so a refusal is never skipped by an exception and
// no connection is opened. Mutation named: catch the exception of CreateSerializer in OwnedObjects.RuleFor and return
// no rule (fail open). Passes on the head it was written against; it pins the documented limit.
using System.Data.Common;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;

namespace Neemle.OrmLite.Tests.Unit.StoredObjects;

public sealed class OwnedNameSerializerFailureTests
{
    private sealed class BrokenSerializerProvider(ISqlProvider inner) : ISqlProvider
    {
        public string Id => "postgres-broken";

        public CapabilitySet Capabilities => inner.Capabilities;

        public IMigrationPlanner? Planner => null;

        public ISerializer CreateSerializer() => throw new InvalidOperationException("no serializer");

        public Node Lower(Node tree) => inner.Lower(tree);

        public Task StampActorAsync(DbConnection connection, DbActorValue actor, CancellationToken ct) =>
            Task.CompletedTask;
    }

    [Fact(DisplayName = "a provider whose serializer cannot be made is stopped at validation: nothing is skipped "
        + "and no connection opens")]
    public async Task A_serializer_that_cannot_be_made_is_not_swallowed()
    {
        var log = new DriverLog();
        await using var source = new DriverSource("Host=fake", log);

        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => MigrationRunner.ApplyAsync(
            source, new BrokenSerializerProvider(PostgresProvider.Instance),
            [new DropTrigger("orders", "row_history_u")]));

        Assert.Equal("no serializer", failure.Message);
        Assert.Equal(0, log.Opens);
        Assert.Empty(log.Commands);
    }
}
