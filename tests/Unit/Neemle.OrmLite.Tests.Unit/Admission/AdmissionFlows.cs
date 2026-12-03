using System.Collections.Concurrent;
using System.Data.Common;
using Neemle.OrmLite.Tests.Unit.Exclusive;

namespace Neemle.OrmLite.Tests.Unit.Admission;

// Flows that each lease one connection through a rig and hold it until the test lets go, started one after the other on
// the test thread: a flow's call reaches the queue (or the open) before the next flow starts, so the arrival order is
// the start order and no sleep decides it.
internal sealed class AdmissionFlows
{
    private readonly TaskCompletionSource[] _admitted;
    private readonly TaskCompletionSource[] _release;
    private readonly ConcurrentQueue<int> _order = new();

    private AdmissionFlows(int count)
    {
        _admitted = Enumerable.Range(0, count).Select(_ => NewSignal()).ToArray();
        _release = Enumerable.Range(0, count).Select(_ => NewSignal()).ToArray();
        Done = new Task[count];
    }

    // Each flow's whole life (open, hold, close); faulted when the open was refused.
    internal Task[] Done { get; }

    // The flows in the order they were admitted.
    internal IReadOnlyList<int> Order => _order.ToArray();

    internal Task Admitted(int flow) => _admitted[flow].Task;

    // The next flow to be admitted that is not in `seen`, whichever it is: callers let go of a raised gate together, so the
    // order in which they reach the queue is theirs to race for, and only the queue's order is the library's to keep.
    internal async Task<int> NextAdmittedAsync(HashSet<int> seen)
    {
        var pending = Enumerable.Range(0, _admitted.Length).Where(i => !seen.Contains(i)).ToArray();
        var first = await Task.WhenAny(pending.Select(i => _admitted[i].Task.ContinueWith(_ => i))).WaitAsync(TimeSpan.FromSeconds(20));
        var index = await first;
        seen.Add(index);
        return index;
    }

    internal void Release(int flow) => _release[flow].TrySetResult();

    internal void ReleaseAll()
    {
        foreach (var signal in _release) signal.TrySetResult();
    }

    // Starts every flow on the lane, in order. The caller's lane scope is entered here, so the scope counts the leases.
    internal static AdmissionFlows Start(GateRig rig, DbLaneKind lane, int count, out DbLaneScope scope,
        Func<int, CancellationToken>? token = null) =>
        Start(rig.DataSource, lane, count, out scope, token);

    internal static AdmissionFlows Start(DbDataSource source, DbLaneKind lane, int count, out DbLaneScope scope,
        Func<int, CancellationToken>? token = null)
    {
        var flows = new AdmissionFlows(count);
        scope = DbLane.Enter(lane);
        for (var i = 0; i < count; i++)
            flows.Done[i] = flows.Run(i, source.OpenConnectionAsync(token?.Invoke(i) ?? default));
        return flows;
    }

    private async Task Run(int flow, ValueTask<DbConnection> open)
    {
        var connection = await open;
        _order.Enqueue(flow);
        _admitted[flow].TrySetResult();
        await _release[flow].Task;
        await connection.CloseAsync();
    }

    private static TaskCompletionSource NewSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);
}
