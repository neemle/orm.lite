using System.Collections;
using System.Data;
using System.Data.Common;

namespace Neemle.OrmLite.Tests.Unit.Maintenance;

// A provider with the maintenance port whose gate, rendering and answer reading are scripted and journalled.
internal sealed class ScriptedProvider(Journal journal) : ISqlProvider, IMaintenanceProvider
{
    public string Id => "scripted";

    public CapabilitySet Capabilities { get; init; } = CapabilitySet.Everything();

    public ISerializer CreateSerializer() => throw new NotSupportedException("the scripted provider renders no query.");

    internal Exception? GateFailure { get; init; }

    internal bool GateIsNoOp { get; init; }

    internal CancellationToken GateToken { get; private set; }

    public ValueTask<IAsyncDisposable?> EnterWriteAsync(DbDataSource source, CancellationToken ct = default)
    {
        journal.Add("gate");
        GateToken = ct;
        if (GateFailure is not null) throw GateFailure;
        return ValueTask.FromResult<IAsyncDisposable?>(GateIsNoOp ? null : new Release(journal));
    }

    public bool CheckpointsBeforeVacuum { get; init; }

    public string RenderCheckpoint() => "checkpoint";

    public string RenderVacuum() => "vacuum";

    public string RenderAnalyze(EntityDescriptor? table) => "analyze " + (table?.Table ?? "*");

    public string RenderReindex(EntityDescriptor? table, IndexDescriptor? index) =>
        "reindex " + (table?.Table ?? index?.Name ?? "*");

    public string RenderIntegrityCheck(int maxFindings) => "integrity " + maxFindings;

    // True: the provider renders a table probe; false (the default) it renders none, as the port's default does.
    internal bool Probes { get; init; }

    public string? RenderTableProbe(EntityDescriptor table)
    {
        journal.Add("probe-render");
        return Probes ? "probe " + table.Table : null;
    }

    internal Queue<MaintenanceStatus> Checkpoints { get; } = new();

    internal IntegrityCheckResult Integrity { get; init; } = new(MaintenanceStatus.Completed, [], false);

    internal Exception? ReadFailure { get; init; }

    internal CancellationToken ReadToken { get; private set; }

    internal int? MaxFindingsRead { get; private set; }

    public ValueTask<MaintenanceStatus> ReadCheckpointAsync(DbDataReader reader, CancellationToken ct)
    {
        journal.Add("read");
        ReadToken = ct;
        if (ReadFailure is not null) throw ReadFailure;
        return ValueTask.FromResult(Checkpoints.Count > 0 ? Checkpoints.Dequeue() : MaintenanceStatus.Completed);
    }

    public ValueTask<IntegrityCheckResult> ReadIntegrityCheckAsync(
        DbDataReader reader, int maxFindings, CancellationToken ct)
    {
        journal.Add("read");
        ReadToken = ct;
        MaxFindingsRead = maxFindings;
        if (ReadFailure is not null) throw ReadFailure;
        return ValueTask.FromResult(Integrity);
    }

    private sealed class Release(Journal journal) : IAsyncDisposable
    {
        public ValueTask DisposeAsync()
        {
            journal.Add("gate-release");
            return default;
        }
    }
}
