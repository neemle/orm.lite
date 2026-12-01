namespace Neemle.OrmLite.Tests.Unit.Exclusive;

// AC-141-05: a failure, a cancellation or the timeout at each step of the acquisition (serialize, open, cross-process
// lock, drain) gives back everything taken and surfaces as the original exception, or as TimeoutException when only the
// timeout fired; afterwards the gate is down, the callers it held back go on, the slot is free and the next acquisition
// is granted.
public sealed class ExclusiveUndoTests
{
    private const string Enter = "ENTER";
    private const string Exit = "EXIT";

    private static GateRig Rig() => GateRig.Of(enter: Enter, exit: Exit);

    private static async Task AssertReleasedAsync(GateRig rig)
    {
        var open = rig.DataSource.OpenConnectionAsync();
        Assert.True(open.IsCompleted, "the gate is still raised");
        await (await open).DisposeAsync();
        var next = rig.Maintenance.AcquireExclusiveAsync();
        Assert.True(next.IsCompleted, "the next acquisition was not granted at once");
        await (await next).DisposeAsync();
    }

    [Fact(DisplayName = "step one, serialize: a cancelled wait for the other acquirer throws OperationCanceledException," +
        " opens nothing and leaves the slot to its holder")]
    public async Task Serialize_cancelled()
    {
        var holder = Rig();
        var other = holder.Second(Enter, Exit);
        var scope = await holder.Maintenance.AcquireExclusiveAsync().Within();
        using var cancellation = new CancellationTokenSource();
        var waiting = other.Maintenance.AcquireExclusiveAsync(ct: cancellation.Token);

        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => waiting.Within());
        Assert.Equal(0, other.Opens);
        await scope.DisposeAsync();
        await AssertReleasedAsync(other);
    }

    [Fact(DisplayName = "step two, open: a connection that fails to open is the exception the call throws, the gate is" +
        " never raised and the next acquisition is granted")]
    public async Task Open_fails()
    {
        var rig = Rig();
        var failure = new IOException("open");
        rig.Ops.OpenFailure = failure;

        var thrown = await Assert.ThrowsAsync<IOException>(() => rig.Maintenance.AcquireExclusiveAsync());

        Assert.Same(failure, thrown);
        Assert.DoesNotContain("execute:" + Enter, rig.Log.Entries);
        rig.Ops.OpenFailure = null;
        await AssertReleasedAsync(rig);
    }

    [Fact(DisplayName = "step two, open: a cancelled open throws OperationCanceledException and one that passes the" +
        " timeout throws TimeoutException, each releasing the slot")]
    public async Task Open_cancelled_or_timed_out()
    {
        var rig = Rig();
        rig.Ops.OnOpen = ct => Task.Delay(Timeout.Infinite, ct);
        using var cancellation = new CancellationTokenSource();
        var cancelled = rig.Maintenance.AcquireExclusiveAsync(ct: cancellation.Token);
        await cancellation.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelled.Within());

        var timeout = await Assert.ThrowsAsync<TimeoutException>(() => rig.Maintenance
            .AcquireExclusiveAsync(new ExclusiveRequest { Timeout = TimeSpan.FromMilliseconds(100) }).Within());

        Assert.Null(timeout.InnerException);
        rig.Ops.OnOpen = null;
        await AssertReleasedAsync(rig);
    }

    [Fact(DisplayName = "step three, cross-process lock: a failing enter command is the exception the call throws, the exit" +
        " command is sent (the lock is uncertain once the enter was issued), the connection is disposed and the next" +
        " acquisition is granted")]
    public async Task Enter_fails()
    {
        var rig = Rig();
        var failure = new GateDbException("enter");
        rig.Ops.OnExecute = (text, _) => text == Enter ? Task.FromException(failure) : Task.CompletedTask;

        var thrown = await Assert.ThrowsAsync<GateDbException>(() => rig.Maintenance.AcquireExclusiveAsync());

        Assert.Same(failure, thrown);
        Assert.Contains("dispose-connection:ops", rig.Log.Entries);
        Assert.Equal(1, rig.Log.Count("execute:" + Exit));
        rig.Ops.OnExecute = null;
        await AssertReleasedAsync(rig);
    }

    [Fact(DisplayName = "step three, cross-process lock: a wait for another session's lock ends with OperationCanceledException" +
        " when the token is cancelled and TimeoutException when the timeout passes, never with a driver timeout")]
    public async Task Enter_waits_are_bounded_by_the_token_alone()
    {
        var rig = Rig();
        rig.Ops.OnExecute = (text, ct) => text == Enter ? Task.Delay(Timeout.Infinite, ct) : Task.CompletedTask;
        using var cancellation = new CancellationTokenSource();
        var cancelled = rig.Maintenance.AcquireExclusiveAsync(ct: cancellation.Token);
        await cancellation.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelled.Within());
        Assert.Equal(1, rig.Log.Count("execute:" + Exit));

        var timeout = await Assert.ThrowsAsync<TimeoutException>(() => rig.Maintenance
            .AcquireExclusiveAsync(new ExclusiveRequest { Timeout = TimeSpan.FromMilliseconds(100) }).Within());

        Assert.Null(timeout.InnerException);
        Assert.DoesNotContain("secret", timeout.Message, StringComparison.Ordinal);
        rig.Ops.OnExecute = null;
        await AssertReleasedAsync(rig);
    }

    [Fact(DisplayName = "the enter command runs with CommandTimeout 0, whatever the request's timeout, and the exit" +
        " command with the driver's default")]
    public async Task Enter_has_no_command_timeout()
    {
        var rig = Rig();

        await using (await rig.Maintenance.AcquireExclusiveAsync(
            new ExclusiveRequest { Timeout = TimeSpan.FromMinutes(5) }).Within())
        {
        }

        var enter = Assert.Single(rig.Ops.Commands, c => c.CommandText == Enter);
        var exit = Assert.Single(rig.Ops.Commands, c => c.CommandText == Exit);
        Assert.True(enter.TimeoutSet);
        Assert.Equal(0, enter.CommandTimeout);
        Assert.False(exit.TimeoutSet);
    }

    [Fact(DisplayName = "when the token and the timeout have both fired the caller's OperationCanceledException wins" +
        " over TimeoutException")]
    public async Task Both_fired_is_the_callers_cancellation()
    {
        var rig = Rig();
        rig.Ops.OnExecute = async (text, ct) =>
        {
            if (text != Enter) return;
            await Task.Delay(500);
            ct.ThrowIfCancellationRequested();
        };
        using var cancellation = new CancellationTokenSource();
        var acquire = rig.Maintenance.AcquireExclusiveAsync(
            new ExclusiveRequest { Timeout = TimeSpan.FromMilliseconds(100) }, cancellation.Token);
        await cancellation.CancelAsync();

        var thrown = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => acquire.Within());

        Assert.IsNotType<TimeoutException>(thrown);
    }

    [Fact(DisplayName = "step four, drain: the timeout passing while connections are in use throws TimeoutException with" +
        " the timeout's value and no connection text, then the exit command runs, the connection is disposed, the gate" +
        " is lowered and the next acquisition is granted")]
    public async Task Drain_times_out()
    {
        var rig = Rig();
        var held = await rig.OpenAsync();
        var limit = TimeSpan.FromMilliseconds(200);

        var late = rig.Maintenance.AcquireExclusiveAsync(new ExclusiveRequest { Timeout = limit });
        var waiter = rig.DataSource.OpenConnectionAsync().AsTask();
        var timeout = await Assert.ThrowsAsync<TimeoutException>(() => late.Within());

        Assert.Null(timeout.InnerException);
        Assert.Contains(limit.ToString(), timeout.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("secret", timeout.Message, StringComparison.Ordinal);
        Assert.True(rig.Log.IndexOf("execute:" + Exit) > rig.Log.IndexOf("execute:" + Enter));
        Assert.Contains("dispose-connection:ops", rig.Log.Entries);
        await using var resumed = await waiter.Within();
        await held.DisposeAsync();
        await resumed.DisposeAsync();
        await AssertReleasedAsync(rig);
    }

    [Fact(DisplayName = "step four, drain: a cancelled token throws OperationCanceledException and runs the same undo")]
    public async Task Drain_cancelled()
    {
        var rig = Rig();
        var held = await rig.OpenAsync();
        using var cancellation = new CancellationTokenSource();
        var acquire = rig.Maintenance.AcquireExclusiveAsync(ct: cancellation.Token);

        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => acquire.Within());
        Assert.Equal(1, rig.Log.Count("execute:" + Exit));
        Assert.Contains("dispose-connection:ops", rig.Log.Entries);
        await held.DisposeAsync();
        await AssertReleasedAsync(rig);
    }

    [Fact(DisplayName = "a failing exit command during the undo does not hide the original exception, and the rest of" +
        " the undo still runs")]
    public async Task Failing_exit_during_undo()
    {
        var rig = Rig();
        rig.Ops.OnExecute = (text, _) => text == Exit ? Task.FromException(new GateDbException("exit")) : Task.CompletedTask;
        var held = await rig.OpenAsync();
        using var cancellation = new CancellationTokenSource();
        var acquire = rig.Maintenance.AcquireExclusiveAsync(ct: cancellation.Token);

        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => acquire.Within());
        Assert.Contains("dispose-connection:ops", rig.Log.Entries);
        rig.Ops.OnExecute = null;
        await held.DisposeAsync();
        await AssertReleasedAsync(rig);
    }

    [Fact(DisplayName = "a provider with no cross-process lock acquires and releases with no command at all")]
    public async Task In_process_scope_sends_no_command()
    {
        var rig = GateRig.Of();

        await using (await rig.Maintenance.AcquireExclusiveAsync().Within())
        {
        }

        Assert.Empty(rig.Ops.Executed);
        Assert.Empty(rig.Sink.Statements);
    }
}
