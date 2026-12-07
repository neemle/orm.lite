using System.Data.Common;

namespace Neemle.OrmLite.Ports.Tests.Fake;

// A third provider built from the public ports alone: a serializer, a capability set and an actor stamp. It supplies
// no migration planner, so the runner uses the lock-free default planner of the core. It names no driver and no
// shipped provider, so it can run in a process where only the Runtime and Sql assemblies are loaded. What it cannot
// do (documents, row history, locks) it declares as unsupported.
public sealed class FakeProvider : ISqlProvider
{
    public const string ProviderId = "fake";

    private readonly FakeDatabase _store;

    public FakeProvider(FakeDatabase store)
    {
        _store = store;
    }

    public string Id => ProviderId;

    // The third-party model of CapabilitySet.Declare: every capability is stated, one per line, and a capability added to
    // the library later makes this list fail to construct until the provider says what it supports.
    public CapabilitySet Capabilities { get; } = CapabilitySet.Declare(
        (Capability.PartialIndex, Support.Native),
        (Capability.AlterConstraint, Support.Native),
        (Capability.ObjectMarker, Support.None),
        (Capability.RowHistoryTriggers, Support.None),
        (Capability.SessionLock, Support.None),
        (Capability.ArrayParameter, Support.Native),
        (Capability.NullSafeEquality, Support.Native),
        (Capability.AggregateFilter, Support.Native),
        (Capability.RowLock, Support.Native),
        (Capability.KeyPreservingRowLock, Support.Native),
        (Capability.JsonDocument, Support.None),
        (Capability.Upsert, Support.Native),
        (Capability.Returning, Support.Native),
        (Capability.IntervalArithmetic, Support.Native),
        (Capability.NamedLock, Support.None),
        (Capability.CatalogGuard, Support.Native),
        (Capability.ExactDecimal, Support.Native),
        (Capability.IndexNullsOrdering, Support.Native),
        (Capability.IndexCollation, Support.Native),
        (Capability.IndexExpression, Support.Native),
        (Capability.CommonTableExpression, Support.Native),
        (Capability.RowLockWait, Support.Native),
        (Capability.Checkpoint, Support.Native),
        (Capability.Vacuum, Support.Native),
        (Capability.Analyze, Support.Native),
        (Capability.Reindex, Support.Native),
        (Capability.IntegrityCheck, Support.Native),
        (Capability.TransactionIsolation, Support.Native),
        (Capability.MigrationTimeouts, Support.Native),
        (Capability.MaterializedView, Support.Native),
        (Capability.Sequence, Support.Native),
        (Capability.ObjectComment, Support.None),
        (Capability.StoredFunction, Support.Native),
        (Capability.TypedJsonKeyIndex, Support.Native),
        (Capability.InvertedIndex, Support.Native),
        (Capability.AlterColumn, Support.Native),
        (Capability.ExclusiveMaintenance, Support.Native),
        (Capability.GeneratedUuid, Support.Native)
    );

    public ISerializer CreateSerializer() => new FakeSerializer();

    public Task StampActorAsync(DbConnection connection, DbActorValue actor, CancellationToken ct)
    {
        _store.Note("stamp:" + actor.Stamp);
        return Task.CompletedTask;
    }
}
