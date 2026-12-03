using Neemle.OrmLite.Tests.Unit.Exclusive;

namespace Neemle.OrmLite.Tests.Unit.Admission;

// ORML-142 S03 (AC-142-03): cancelling is the only way out of the queue. A token that is already cancelled never
// queues and never takes a slot; a waiter that is cancelled leaves the queue alone, takes nothing and keeps no gate
// ticket, and the others are admitted in their original order; a slot is returned by closing the connection, not by
// cancelling after admission; and a waiter that is granted a slot and cancelled at the same instant keeps it.
public sealed class AdmissionCancelTests
{
    private static GateRig Rig(int request) => GateRig.Of(options: o => o.Admission.Request.MaxActive = request);

    // Nothing holds a slot or a gate ticket: a new open is admitted at once and an exclusive acquisition is granted at once.
    private static async Task AssertNothingIsHeldAsync(GateRig rig)
    {
        var open = rig.DataSource.OpenConnectionAsync();
        Assert.True(open.IsCompleted, "a slot is still held");
        await (await open).DisposeAsync();
        var acquire = rig.Maintenance.AcquireExclusiveAsync();
        Assert.True(acquire.IsCompleted, "a gate ticket is still held");
        await (await acquire).DisposeAsync();
    }

    [Fact(DisplayName = "a token that is already cancelled throws OperationCanceledException at once and opens nothing, with the limit full")]
    public async Task A_cancelled_token_is_not_queued_when_full()
    {
        var rig = Rig(1);
        var holders = AdmissionFlows.Start(rig, DbLaneKind.Request, 1, out var scope);
        using var _ = scope;
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        var attempt = rig.DataSource.OpenConnectionAsync(cancelled.Token);

        Assert.True(attempt.IsCompleted, "a pre-cancelled caller must not wait");
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => attempt.AsTask());
        Assert.Equal(1, rig.Request.Opens);
        holders.ReleaseAll();
        await Task.WhenAll(holders.Done).Within();
        await AssertNothingIsHeldAsync(rig);
    }

    [Fact(DisplayName = "a token that is already cancelled takes no slot and opens nothing even when the limit has room")]
    public async Task A_cancelled_token_takes_no_slot_when_free()
    {
        var rig = Rig(1);
        using var _ = DbLane.Enter(DbLaneKind.Request);
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => rig.DataSource.OpenConnectionAsync(cancelled.Token).AsTask());

        Assert.Equal(0, rig.Request.Opens);
        await AssertNothingIsHeldAsync(rig);
    }

    [Fact(DisplayName = "cancelling the third of five waiters throws for it only, takes no slot and no ticket, and the other four are admitted in their original order")]
    public async Task Cancelling_one_waiter_leaves_the_others_in_order()
    {
        var rig = Rig(1);
        using var third = new CancellationTokenSource();
        var flows = AdmissionFlows.Start(rig, DbLaneKind.Request, 6, out var scope,
            token: i => i == 3 ? third.Token : default);
        using var _ = scope;
        Assert.Equal([0], flows.Order);
        Assert.All(new[] { 1, 2, 3, 4, 5 }, i => Assert.False(flows.Admitted(i).IsCompleted));

        await third.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => flows.Done[3].Within());
        Assert.True(flows.Done[3].IsCanceled);
        Assert.All(new[] { 1, 2, 4, 5 }, i => Assert.False(flows.Admitted(i).IsCompleted));
        Assert.Equal(1, rig.Request.Opens);
        Assert.Equal(1, scope.HeldLeases);
        foreach (var (release, next) in new[] { (0, 1), (1, 2), (2, 4), (4, 5) })
        {
            flows.Release(release);
            await flows.Admitted(next).Within();
        }
        flows.ReleaseAll();
        await Task.WhenAll(flows.Done.Where((_, i) => i != 3)).Within();

        Assert.Equal([0, 1, 2, 4, 5], flows.Order);
        Assert.Equal(1, scope.PeakLeases);
        await AssertNothingIsHeldAsync(rig);
    }

    [Fact(DisplayName = "cancelling a token after its flow was admitted does not return the slot: the next waiter stays queued until the connection is closed")]
    public async Task Cancelling_after_admission_does_not_return_the_slot()
    {
        var rig = Rig(1);
        using var cancel = new CancellationTokenSource();
        var flows = AdmissionFlows.Start(rig, DbLaneKind.Request, 2, out var scope,
            token: i => i == 0 ? cancel.Token : default);
        using var _ = scope;
        Assert.Equal([0], flows.Order);

        await cancel.CancelAsync();

        await Wait.StaysPending(flows.Done[1]);
        Assert.Equal(1, rig.Request.Opens);
        flows.Release(0);
        await flows.Admitted(1).Within();
        flows.ReleaseAll();
        await Task.WhenAll(flows.Done).Within();
        await AssertNothingIsHeldAsync(rig);
    }

    [Fact(DisplayName = "a release and a cancellation of the head waiter at the same instant never lose the slot: whichever wins, the next caller is admitted at once")]
    public async Task A_grant_and_a_cancel_racing_never_lose_the_slot()
    {
        var rig = Rig(1);
        using var _ = DbLane.Enter(DbLaneKind.Request);
        for (var round = 0; round < 30_000; round++)
        {
            var holder = await rig.DataSource.OpenConnectionAsync().AsTask().Within();
            using var cancel = new CancellationTokenSource();
            var waiter = rig.DataSource.OpenConnectionAsync(cancel.Token).AsTask();
            var start = new TaskCompletionSource();
            var close = Task.Run(async () =>
            {
                await start.Task;
                await holder.CloseAsync();
            });
            var abandon = Task.Run(async () =>
            {
                await start.Task;
                await cancel.CancelAsync();
            });

            start.SetResult();
            await Task.WhenAll(close, abandon).Within();
            try
            {
                await using var admitted = await waiter.Within();
            }
            catch (OperationCanceledException)
            {
            }

            await using var next = await rig.DataSource.OpenConnectionAsync().AsTask().Within();
        }
    }
}
