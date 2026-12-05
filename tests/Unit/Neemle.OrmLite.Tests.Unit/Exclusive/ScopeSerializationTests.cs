namespace Neemle.OrmLite.Tests.Unit.Exclusive;

// ORML-373 at the unit tier: the commands and the disposal of one exclusive scope are serialized by the scope itself.
public sealed class ScopeSerializationTests
{
    private const string Exit = "EXIT";

    private static TaskCompletionSource Gate() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    // Makes the vacuum command wait until `release`, tells when it is in flight, and logs when it ends.
    private static void HoldVacuum(GateRig rig, TaskCompletionSource started, TaskCompletionSource release) =>
        rig.Ops.OnExecute = async (text, _) =>
        {
            if (text != "vacuum") return;
            started.TrySetResult();
            await release.Task.Within();
            rig.Log.Add("vacuum-done");
        };

    [Fact(DisplayName = "a waiting call whose token is cancelled throws OperationCanceledException, sends nothing and" +
        " leaves the scope free for the next call")]
    public async Task A_cancelled_waiter_leaves_the_scope_free()
    {
        var rig = GateRig.Of(enter: "ENTER", exit: Exit);
        var started = Gate();
        var release = Gate();
        HoldVacuum(rig, started, release);
        await using var scope = await rig.Maintenance.AcquireExclusiveAsync().Within();
        var first = scope.Maintenance.VacuumAsync();
        await started.Task.Within();
        using var cancellation = new CancellationTokenSource();
        var waiter = scope.Maintenance.CheckpointAsync(ct: cancellation.Token);
        await Wait.StaysPending(waiter);

        await cancellation.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiter.Within());
        Assert.False(first.IsCompleted);
        release.TrySetResult();
        await first.Within();
        var next = await scope.Maintenance.CheckpointAsync().Within();

        Assert.Equal(MaintenanceStatus.Completed, next.Status);
        Assert.Equal(1, rig.Log.Count("execute:checkpoint"));
    }

    [Fact(DisplayName = "many calls started together run strictly one at a time, each to its end, none overlapping")]
    public async Task Concurrent_calls_never_overlap()
    {
        var rig = GateRig.Of();
        int active = 0, overlap = 0, finished = 0;
        rig.Ops.OnExecute = async (text, _) =>
        {
            if (text is not ("vacuum" or "checkpoint")) return;
            if (Interlocked.Increment(ref active) > 1) Interlocked.Increment(ref overlap);
            await Task.Delay(15);
            Interlocked.Decrement(ref active);
            Interlocked.Increment(ref finished);
        };
        await using var scope = await rig.Maintenance.AcquireExclusiveAsync().Within();

        var calls = Enumerable.Range(0, 8)
            .Select(i => i % 2 == 0 ? (Task)scope.Maintenance.VacuumAsync() : scope.Maintenance.CheckpointAsync())
            .ToArray();
        await Task.WhenAll(calls).Within();

        Assert.Equal(0, overlap);
        Assert.Equal(8, finished);
    }

    [Fact(DisplayName = "a call that is waiting when the disposal begins throws ObjectDisposedException and sends" +
        " nothing; the running call finishes first")]
    public async Task A_waiter_through_a_disposal_throws_ObjectDisposedException()
    {
        var rig = GateRig.Of(enter: "ENTER", exit: Exit);
        var started = Gate();
        var release = Gate();
        HoldVacuum(rig, started, release);
        var scope = await rig.Maintenance.AcquireExclusiveAsync().Within();
        var running = scope.Maintenance.VacuumAsync();
        await started.Task.Within();
        var waiter = scope.Maintenance.CheckpointAsync();
        var disposing = scope.DisposeAsync().AsTask();
        await Wait.StaysPending(waiter);
        await Wait.StaysPending(disposing);

        release.TrySetResult();

        Assert.Equal(MaintenanceStatus.Completed, (await running.Within()).Status);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => waiter.Within());
        await disposing.Within();
        Assert.Equal(0, rig.Log.Count("execute:checkpoint"));
        Assert.Equal(1, rig.Log.Count("execute:" + Exit));
    }

    [Fact(DisplayName = "disposal during a running call sends the exit command only after that call ends, and" +
        " disposes the connection after the exit command")]
    public async Task Disposal_orders_after_the_running_call()
    {
        var rig = GateRig.Of(enter: "ENTER", exit: Exit);
        var started = Gate();
        var release = Gate();
        HoldVacuum(rig, started, release);
        var scope = await rig.Maintenance.AcquireExclusiveAsync().Within();
        var running = scope.Maintenance.VacuumAsync();
        await started.Task.Within();
        var disposing = scope.DisposeAsync().AsTask();
        await Wait.StaysPending(disposing);

        release.TrySetResult();
        await running.Within();
        await disposing.Within();

        var log = rig.Log;
        Assert.True(log.IndexOf("vacuum-done") < log.IndexOf("execute:" + Exit));
        Assert.True(log.IndexOf("execute:" + Exit) < log.IndexOf("dispose-connection:ops"));
        Assert.Equal(1, log.Count("dispose-connection:ops"));
    }

    [Fact(DisplayName = "a second disposal during a running call returns at once and sends nothing; the exit command" +
        " is sent once, after the call")]
    public async Task Disposing_twice_during_a_call()
    {
        var rig = GateRig.Of(enter: "ENTER", exit: Exit);
        var started = Gate();
        var release = Gate();
        HoldVacuum(rig, started, release);
        var scope = await rig.Maintenance.AcquireExclusiveAsync().Within();
        var running = scope.Maintenance.VacuumAsync();
        await started.Task.Within();
        var first = scope.DisposeAsync().AsTask();

        await scope.DisposeAsync().AsTask().Within();
        Assert.False(first.IsCompleted);
        Assert.Equal(0, rig.Log.Count("execute:" + Exit));
        release.TrySetResult();
        await running.Within();
        await first.Within();

        Assert.Equal(1, rig.Log.Count("execute:" + Exit));
    }

    [Fact(DisplayName = "a command that fails gives the scope's turn back: the next call runs and the scope ends" +
        " cleanly")]
    public async Task A_failed_command_frees_the_scope()
    {
        var rig = GateRig.Of(enter: "ENTER", exit: Exit);
        var failure = new InvalidOperationException("vacuum");
        var scope = await rig.Maintenance.AcquireExclusiveAsync().Within();
        rig.Ops.ExecuteFailure = failure;
        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(() => scope.Maintenance.VacuumAsync());
        Assert.Same(failure, thrown);
        rig.Ops.ExecuteFailure = null;

        var next = await scope.Maintenance.CheckpointAsync().Within();
        await scope.DisposeAsync().AsTask().Within();

        Assert.Equal(MaintenanceStatus.Completed, next.Status);
        Assert.Equal(1, rig.Log.Count("execute:" + Exit));
    }

    [Fact(DisplayName = "disposal with no call running ends the scope at once: the exit command, then the connection")]
    public async Task Disposal_without_a_running_call()
    {
        var rig = GateRig.Of(enter: "ENTER", exit: Exit);
        var scope = await rig.Maintenance.AcquireExclusiveAsync().Within();
        await scope.Maintenance.VacuumAsync().Within();

        var disposing = scope.DisposeAsync().AsTask();

        await disposing.Within();
        var log = rig.Log;
        Assert.True(log.IndexOf("execute:" + Exit) < log.IndexOf("dispose-connection:ops"));
        Assert.Throws<ObjectDisposedException>(() => scope.Maintenance);
    }

    [Fact(DisplayName = "the wait for the scope's turn does not resume on the caller's context: a call that waited" +
        " finishes although that context is never pumped")]
    public async Task The_wait_for_the_turn_does_not_post_to_the_callers_context()
    {
        var rig = GateRig.Of();
        var started = Gate();
        var release = Gate();
        HoldVacuum(rig, started, release);
        var scope = await rig.Maintenance.AcquireExclusiveAsync().Within();
        var first = scope.Maintenance.VacuumAsync();
        await started.Task.Within();
        var context = new NeverPumpedContext();
        var waiter = InvokeUnder(context, () => scope.Maintenance.CheckpointAsync());
        await Wait.StaysPending(waiter);

        release.TrySetResult();

        await first.Within();
        await waiter.Within();
        Assert.Equal(0, context.Posts);
        // The scope is not disposed here: a regression of this test would leave its turn held and disposal would wait.
    }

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
