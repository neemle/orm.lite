namespace Neemle.OrmLite.Tests.Unit.Exclusive;

// AC-141-01/06 at the unit tier: what the scope's maintenance runs on, and how a scope ends, whatever way it ends.
public sealed class ExclusiveScopeLifetimeTests
{
    private const string Enter = "ENTER";
    private const string Exit = "EXIT";

    private static GateRig Rig() => GateRig.Of(enter: Enter, exit: Exit);

    [Fact(DisplayName = "the scope's maintenance runs on the scope's own connection: one connection opened in all, no" +
        " writer gate entered, and the commands answer Completed")]
    public async Task Maintenance_uses_the_scope_connection()
    {
        var rig = Rig();
        await using var scope = await rig.Maintenance.AcquireExclusiveAsync().Within();

        var vacuum = await scope.Maintenance.VacuumAsync().Within();
        var checkpoint = await scope.Maintenance.CheckpointAsync().Within();

        Assert.Equal(MaintenanceStatus.Completed, vacuum.Status);
        Assert.Equal(MaintenanceStatus.Completed, checkpoint.Status);
        Assert.Equal(1, rig.Opens);
        Assert.Equal(1, rig.Ops.Opens);
        Assert.Equal(0, rig.Provider.WriteGates);
        Assert.Single(rig.Ops.Commands.Select(c => c.Owner).Distinct());
        Assert.Equal([Enter, "vacuum", "checkpoint"], rig.Ops.Executed.Select(e => e.Text));
    }

    [Fact(DisplayName = "the scope's maintenance does not wait at the gate it raised, even while another flow's maintenance" +
        " call holds the writer gate and waits at it")]
    public async Task Maintenance_enters_neither_gate()
    {
        var rig = Rig();
        var scope = await rig.Maintenance.AcquireExclusiveAsync().Within();
        var other = rig.Second().Maintenance.CheckpointAsync();
        Assert.False(other.IsCompleted);

        var vacuum = await scope.Maintenance.VacuumAsync().Within();

        Assert.Equal(MaintenanceStatus.Completed, vacuum.Status);
        Assert.Equal(0, rig.Provider.WriteGates);
        await scope.DisposeAsync();
        await other.Within();
    }

    [Fact(DisplayName = "disposing runs the exit command, then disposes the connection, then lowers the gate")]
    public async Task Dispose_order()
    {
        var rig = Rig();
        var scope = await rig.Maintenance.AcquireExclusiveAsync().Within();
        var late = rig.DataSource.OpenConnectionAsync().AsTask();

        await scope.DisposeAsync();
        await using var resumed = await late.Within();

        var log = rig.Log;
        Assert.True(log.IndexOf("execute:" + Exit) < log.IndexOf("dispose-connection:ops"));
        Assert.True(log.IndexOf("dispose-connection:ops") < log.IndexOf("open:background"));
    }

    [Fact(DisplayName = "disposing twice, one after the other or at once, runs the exit command once and does not throw")]
    public async Task Dispose_is_idempotent()
    {
        var rig = Rig();
        var scope = await rig.Maintenance.AcquireExclusiveAsync().Within();

        await scope.DisposeAsync();
        await scope.DisposeAsync();
        var second = await rig.Maintenance.AcquireExclusiveAsync().Within();
        await Task.WhenAll(second.DisposeAsync().AsTask(), second.DisposeAsync().AsTask());

        Assert.Equal(2, rig.Log.Count("execute:" + Exit));
        Assert.Equal(2, rig.Log.Count("dispose-connection:ops"));
    }

    [Fact(DisplayName = "after disposal the scope's Maintenance throws ObjectDisposedException, and so does a command of a" +
        " Maintenance captured before it, which sends nothing")]
    public async Task After_dispose()
    {
        var rig = Rig();
        var scope = await rig.Maintenance.AcquireExclusiveAsync().Within();
        var captured = scope.Maintenance;
        await scope.DisposeAsync();
        var sent = rig.Ops.Executed.Count;

        Assert.Throws<ObjectDisposedException>(() => scope.Maintenance);
        await Assert.ThrowsAsync<ObjectDisposedException>(() => captured.VacuumAsync());

        Assert.Equal(sent, rig.Ops.Executed.Count);
    }

    [Fact(DisplayName = "an exit command that fails on a connection that is gone is ignored: disposal completes, the gate" +
        " is lowered and the next acquisition is granted")]
    public async Task Exit_failure_on_a_lost_session_is_swallowed()
    {
        foreach (Exception lost in new Exception[] { new GateDbException("terminated"), new InvalidOperationException("broken") })
        {
            var rig = Rig();
            var scope = await rig.Maintenance.AcquireExclusiveAsync().Within();
            rig.Ops.OnExecute = (text, _) => text == Exit ? Task.FromException(lost) : Task.CompletedTask;

            await scope.DisposeAsync();

            Assert.Contains("dispose-connection:ops", rig.Log.Entries);
            var open = rig.DataSource.OpenConnectionAsync();
            Assert.True(open.IsCompleted);
            await (await open).DisposeAsync();
            rig.Ops.OnExecute = null;
            await (await rig.Maintenance.AcquireExclusiveAsync().Within()).DisposeAsync();
        }
    }

    [Fact(DisplayName = "any other exit failure reaches the caller of DisposeAsync, but the connection is still disposed," +
        " the gate lowered and the slot freed")]
    public async Task Other_exit_failure_propagates_after_the_release()
    {
        var rig = Rig();
        var scope = await rig.Maintenance.AcquireExclusiveAsync().Within();
        var failure = new NotSupportedException("exit");
        rig.Ops.OnExecute = (text, _) => text == Exit ? Task.FromException(failure) : Task.CompletedTask;

        var thrown = await Assert.ThrowsAsync<NotSupportedException>(() => scope.DisposeAsync().AsTask());

        Assert.Same(failure, thrown);
        Assert.Contains("dispose-connection:ops", rig.Log.Entries);
        var open = rig.DataSource.OpenConnectionAsync();
        Assert.True(open.IsCompleted);
        await (await open).DisposeAsync();
        rig.Ops.OnExecute = null;
        await (await rig.Maintenance.AcquireExclusiveAsync().Within()).DisposeAsync();
    }

    [Fact(DisplayName = "disposal never uses the acquisition's token: the exit command is sent with a token that cannot" +
        " be cancelled, even after the token was cancelled")]
    public async Task Dispose_ignores_the_acquisition_token()
    {
        var rig = Rig();
        using var cancellation = new CancellationTokenSource();
        var scope = await rig.Maintenance.AcquireExclusiveAsync(
            new ExclusiveRequest { Timeout = TimeSpan.FromMinutes(1) }, cancellation.Token).Within();
        await cancellation.CancelAsync();

        await scope.DisposeAsync();

        Assert.Equal((Exit, false), rig.Ops.Executed.Last());
        Assert.True(rig.Ops.Executed.First().Cancelable);
    }

    [Fact(DisplayName = "the timeout bounds only the acquisition: a scope granted within it is held past it and still" +
        " runs maintenance")]
    public async Task Timeout_does_not_bound_the_hold()
    {
        var rig = Rig();
        await using var scope = await rig.Maintenance.AcquireExclusiveAsync(
            new ExclusiveRequest { Timeout = TimeSpan.FromMilliseconds(100) }).Within();

        await Task.Delay(Wait.Margin);
        var vacuum = await scope.Maintenance.VacuumAsync().Within();

        Assert.Equal(MaintenanceStatus.Completed, vacuum.Status);
    }

    [Fact(DisplayName = "a holder that throws inside await using releases everything: the callers it held back go on and" +
        " the next acquisition is granted")]
    public async Task Holder_failure_releases()
    {
        var rig = Rig();
        Task<System.Data.Common.DbConnection> late = null!;
        var failure = new InvalidOperationException("holder");

        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(async () =>
        {
            await using var scope = await rig.Maintenance.AcquireExclusiveAsync().Within();
            late = rig.DataSource.OpenConnectionAsync().AsTask();
            throw failure;
        });

        Assert.Same(failure, thrown);
        await (await late.Within()).DisposeAsync();
        await (await rig.Maintenance.AcquireExclusiveAsync().Within()).DisposeAsync();
    }

    [Fact(DisplayName = "a holder whose maintenance call is cancelled keeps a usable scope that still ends cleanly")]
    public async Task Holder_cancellation()
    {
        var rig = Rig();
        await using var scope = await rig.Maintenance.AcquireExclusiveAsync().Within();
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => scope.Maintenance.VacuumAsync(ct: cancellation.Token));

        Assert.Equal(MaintenanceStatus.Completed, (await scope.Maintenance.VacuumAsync().Within()).Status);
    }

    [Fact(DisplayName = "the serialization slot is freed after the gate is lowered, so a waiting acquirer's raise is never" +
        " undone by the scope it followed (a scheduling race: many rounds)")]
    public async Task Slot_is_released_after_the_gate_is_lowered()
    {
        var first = GateRig.Of();
        var second = first.Second();
        for (var round = 0; round < 4000; round++)
        {
            var scope = await first.Maintenance.AcquireExclusiveAsync().Within();
            var follower = second.Maintenance.AcquireExclusiveAsync();

            await scope.DisposeAsync();
            var granted = await follower.Within();
            var late = first.DataSource.OpenConnectionAsync();

            Assert.False(late.IsCompleted, "round " + round + ": the earlier scope's disposal lowered the next one's gate");
            await granted.DisposeAsync();
            await (await late.AsTask().Within()).DisposeAsync();
        }
    }
}
