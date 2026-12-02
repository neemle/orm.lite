using System.Data.Common;
using Neemle.OrmLite.Tests.Integration.Exclusive;

namespace Neemle.OrmLite.Tests.Integration.Admission;

// The helpers of the admission tests on real engines: a flow that does not inherit the caller's writer pass, a counter of
// the connections held at once, and the one read every test uses to ask "is the slot free".
internal static class AdmissionEngine
{
    // The work of another request: it runs in an execution context of its own, so it inherits neither the caller's lane
    // scope nor a writer pass the caller holds.
    internal static Task<T> Flow<T>(Func<Task<T>> body)
    {
        using var _ = ExecutionContext.SuppressFlow();
        return Task.Run(body);
    }

    internal static Task Flow(Func<Task> body)
    {
        using var _ = ExecutionContext.SuppressFlow();
        return Task.Run(body);
    }

    // The read of another flow on the context: pending while the slot is held, complete once it is free.
    // A flow with no lane scope runs on the Background lane; a test whose limit is on the Request lane says so.
    internal static Task<long> Read(OrmContext context, CancellationToken ct = default, DbLaneKind lane = DbLaneKind.Background) =>
        Flow(async () =>
        {
            using var _ = DbLane.Enter(lane);
            return await Waits.ReadCountAsync(context, ct);
        });
}

// How many flows hold a connection at once, and the most there ever were (the limit must never be exceeded).
internal sealed class Held
{
    private int _now;
    private int _peak;

    internal int Now => Volatile.Read(ref _now);

    internal int Peak => Volatile.Read(ref _peak);

    internal IDisposable Enter()
    {
        var now = Interlocked.Increment(ref _now);
        int peak;
        while (now > (peak = Volatile.Read(ref _peak)) && Interlocked.CompareExchange(ref _peak, now, peak) != peak)
        {
        }
        return new Leave(this);
    }

    private sealed class Leave(Held owner) : IDisposable
    {
        private int _done;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _done, 1) == 0) Interlocked.Decrement(ref owner._now);
        }
    }
}
