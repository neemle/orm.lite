using System.Data.Common;
using Neemle.OrmLite;
using Neemle.OrmLite.Postgres;

namespace FoundationProof;

internal sealed class ProbeProvider(Probe probe) : ISqlProvider
{
    public string Id => "proof";
    public CapabilitySet Capabilities => CapabilitySet.Declare(
        (Capability.PartialIndex, Support.Native),
        (Capability.AlterConstraint, Support.Native),
        (Capability.ObjectMarker, Support.Native),
        (Capability.RowHistoryTriggers, Support.Native),
        (Capability.SessionLock, Support.Native),
        (Capability.ArrayParameter, Support.Native),
        (Capability.NullSafeEquality, Support.Native),
        (Capability.AggregateFilter, Support.Native),
        (Capability.RowLock, Support.Native),
        (Capability.KeyPreservingRowLock, Support.Native),
        (Capability.JsonDocument, Support.Native),
        (Capability.Upsert, Support.Native),
        (Capability.Returning, Support.Native),
        (Capability.IntervalArithmetic, Support.Native),
        (Capability.NamedLock, Support.Native),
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
        (Capability.ObjectComment, Support.Native),
        (Capability.StoredFunction, Support.Native),
        (Capability.TypedJsonKeyIndex, Support.Native),
        (Capability.InvertedIndex, Support.Native),
        (Capability.AlterColumn, Support.Native),
        (Capability.ExclusiveMaintenance, Support.Native),
        (Capability.GeneratedUuid, Support.Native)
    );
    public ISerializer CreateSerializer() => PostgresProvider.Instance.CreateSerializer();
    public Task ClearActorAsync(DbConnection connection, CancellationToken ct)
    {
        probe.Actors++;
        return Task.CompletedTask;
    }
    public Task StampActorAsync(DbConnection connection, DbActorValue actor, CancellationToken ct) =>
        ClearActorAsync(connection, ct);
}
