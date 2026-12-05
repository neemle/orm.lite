// Provenance (ORML-373, section 803 FULL, finding R1): reviewer-authored test source, placed with its repro for R2
// (a call without a hop strands the scope's turn on a never-pumped caller context, a documented limit) left out.
namespace Neemle.OrmLite.Tests.Unit.Exclusive;

// ORML-373 attack: the scope's mutex guards process-wide state (the raised database gate, the held acquisition
// slot), so taking it for the disposal must not resume on the caller's context.
public sealed class ScopeCallerContextAttackTests
{
    private const string Exit = "EXIT";

    private static TaskCompletionSource Gate() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    // The synchronous part of the call runs with the context current, so a captured context would be this one.
    private static Task InvokeUnder(SynchronizationContext context, Func<Task> call)
    {
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(context);
        try
        {
            return call();
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }
    }

    [Fact(DisplayName = "a disposal taken under a caller context that stops pumping still ends the scope and frees" +
        " the gate")]
    public async Task Disposal_taken_under_an_unpumped_context_still_ends_the_scope()
    {
        var rig = GateRig.Of(enter: "ENTER", exit: Exit);
        var started = Gate();
        var release = Gate();
        rig.Ops.OnExecute = async (text, _) =>
        {
            if (text != "vacuum") return;
            started.TrySetResult();
            await release.Task.WaitAsync(TimeSpan.FromSeconds(2));
        };
        var scope = await rig.Maintenance.AcquireExclusiveAsync().Within();
        var running = scope.Maintenance.VacuumAsync();
        await started.Task.Within();

        var context = new NeverPumpedContext();
        var disposing = InvokeUnder(context, () => scope.DisposeAsync().AsTask());
        await Wait.StaysPending(disposing);

        release.TrySetResult();
        await running.Within();

        var finished = await Task.WhenAny(disposing, Task.Delay(1000)) == disposing;
        Assert.True(finished, "the disposal resumed on the caller's context: the exit command, the connection, the "
            + "gate and the slot are never reached.");
        Assert.Equal(1, rig.Log.Count("execute:" + Exit));
        Assert.Equal(0, context.Posts);
    }

    // A context that takes every post and never runs it.
    private sealed class NeverPumpedContext : SynchronizationContext
    {
        private int _posts;

        internal int Posts => Volatile.Read(ref _posts);

        public override void Post(SendOrPostCallback d, object? state) => Interlocked.Increment(ref _posts);

        public override void Send(SendOrPostCallback d, object? state) =>
            throw new InvalidOperationException("the caller's context is never entered synchronously.");
    }
}
