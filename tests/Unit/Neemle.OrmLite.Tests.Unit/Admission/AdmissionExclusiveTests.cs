using Neemle.OrmLite.Tests.Unit.Exclusive;

namespace Neemle.OrmLite.Tests.Unit.Admission;

// ORML-142 S08 (AC-142-12): a caller waiting in the admission queue already holds its ORML-141 ticket, so an exclusive
// acquisition waits for it: the scope is granted only after every caller that was in or ahead of the queue at the raise
// has run, in arrival order. Callers that arrive after the raise wait at the gate, holding nothing. The acquisition's own
// cancellation lowers the gate and leaves the queue as it was, and a waiter that cancels takes its ticket and slot nowhere.
public sealed class AdmissionExclusiveTests
{
    private static GateRig Rig() => GateRig.Of(options: o => o.Admission.Request.MaxActive = 1);

    [Fact(DisplayName = "one lease held and five waiters queued, then an acquisition: the scope is granted only after the six callers ran in arrival order, and a caller that arrives after the raise runs after the scope")]
    public async Task The_scope_waits_for_the_whole_queue()
    {
        var rig = Rig();
        var flows = AdmissionFlows.Start(rig, DbLaneKind.Request, 6, out var scope);
        using var _ = scope;
        Assert.Equal([0], flows.Order);

        var acquiring = rig.Maintenance.AcquireExclusiveAsync();
        var late = AdmissionFlows.Start(rig, DbLaneKind.Request, 1, out var lateScope);
        using var __ = lateScope;

        for (var i = 0; i < 5; i++)
        {
            await Wait.StaysPending(acquiring);
            flows.Release(i);
            await flows.Admitted(i + 1).Within();
        }
        await Wait.StaysPending(acquiring);
        flows.Release(5);
        var granted = await acquiring.Within();

        Assert.Equal([0, 1, 2, 3, 4, 5], flows.Order);
        Assert.Empty(late.Order);
        Assert.False(late.Admitted(0).IsCompleted);
        await granted.DisposeAsync();
        await late.Admitted(0).Within();
        late.ReleaseAll();
        flows.ReleaseAll();
        await Task.WhenAll(flows.Done.Concat(late.Done)).Within();
        await AdmissionAsserts.SlotIsFreeAsync(rig);
    }

    [Fact(DisplayName = "the acquisition's own cancellation lowers the gate: the queued waiters complete in order and a caller held at the gate goes on")]
    public async Task A_cancelled_acquisition_leaves_the_queue_as_it_was()
    {
        var rig = Rig();
        var flows = AdmissionFlows.Start(rig, DbLaneKind.Request, 4, out var scope);
        using var _ = scope;
        using var cancel = new CancellationTokenSource();
        var acquiring = rig.Maintenance.AcquireExclusiveAsync(ct: cancel.Token);
        var late = AdmissionFlows.Start(rig, DbLaneKind.Request, 1, out var lateScope);
        using var __ = lateScope;
        await Wait.StaysPending(late.Done[0]);

        await cancel.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => acquiring.Within());
        for (var i = 0; i < 3; i++)
        {
            flows.Release(i);
            await flows.Admitted(i + 1).Within();
        }
        flows.Release(3);
        await late.Admitted(0).Within();
        late.ReleaseAll();
        flows.ReleaseAll();
        await Task.WhenAll(flows.Done.Concat(late.Done)).Within();
        Assert.Equal([0, 1, 2, 3], flows.Order);
        await AdmissionAsserts.SlotIsFreeAsync(rig);
    }

    [Fact(DisplayName = "a waiter whose own token is cancelled while it is queued releases its ticket: the drain does not wait for it, and no slot is left behind")]
    public async Task A_cancelled_waiter_does_not_hold_the_drain()
    {
        var rig = Rig();
        using var cancel = new CancellationTokenSource();
        var flows = AdmissionFlows.Start(rig, DbLaneKind.Request, 2, out var scope, token: i => i == 1 ? cancel.Token : default);
        using var _ = scope;
        var acquiring = rig.Maintenance.AcquireExclusiveAsync();
        await Wait.StaysPending(acquiring);

        await cancel.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => flows.Done[1].Within());
        await Wait.StaysPending(acquiring);
        flows.Release(0);
        await using (await acquiring.Within()) { }

        await AdmissionAsserts.SlotIsFreeAsync(rig);
    }
}
