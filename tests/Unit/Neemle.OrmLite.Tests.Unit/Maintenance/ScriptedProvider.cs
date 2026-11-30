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

    public string RenderCheckpoint() => "checkpoint";


    internal Queue<MaintenanceStatus> Checkpoints { get; } = new();

    internal Exception? ReadFailure { get; init; }

    internal CancellationToken ReadToken { get; private set; }

    public ValueTask<MaintenanceStatus> ReadCheckpointAsync(DbDataReader reader, CancellationToken ct)
    {
        journal.Add("read");
        ReadToken = ct;
        if (ReadFailure is not null) throw ReadFailure;
        return ValueTask.FromResult(Checkpoints.Count > 0 ? Checkpoints.Dequeue() : MaintenanceStatus.Completed);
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
