using Neemle.OrmLite.Tests.Unit.Exclusive;

namespace Neemle.OrmLite.Tests.Unit.Admission;

// ORML-142 S02 (AC-142-02): the queue in front of a lane hands out at most MaxActive connections at once, queues every
// other caller without rejecting any, and admits them one by one in arrival order as connections are given back. The
// number held is read from the lane scope the flows run in (it counts each lease); the number queued is what has not
// opened.
public sealed class AdmissionFifoTests
{
    private static GateRig Rig(int request, int? background = null) =>
        GateRig.Of(options: o =>
        {
            o.Admission.Request.MaxActive = request;
            o.Admission.Background.MaxActive = background;
        });

    [Fact(DisplayName = "MaxActive 2 and 10,000 flows: exactly 2 hold a connection, 9,998 wait, none is rejected, and each release admits the next in arrival order until all have completed")]
    public async Task Ten_thousand_flows_are_admitted_two_at_a_time_in_arrival_order()
    {
        const int Count = 10_000;
        var rig = Rig(2);

        var flows = AdmissionFlows.Start(rig, DbLaneKind.Request, Count, out var scope);
        using var _ = scope;

        Assert.Equal([0, 1], flows.Order);
        Assert.Equal(2, scope.HeldLeases);
        Assert.Equal(2, scope.PeakLeases);
        Assert.Equal(2, rig.Request.Opens);
        Assert.All(Enumerable.Range(2, 9_998), i => Assert.False(flows.Admitted(i).IsCompleted));

        for (var k = 0; k < Count - 2; k++)
        {
            flows.Release(k);
            await flows.Admitted(k + 2).Within();
            Assert.True(scope.HeldLeases <= 2, "more than two connections were held at one instant");
        }
        flows.ReleaseAll();
        await Task.WhenAll(flows.Done).Within();

        Assert.Equal(Enumerable.Range(0, Count), flows.Order);
        Assert.Equal(2, scope.PeakLeases);
        Assert.Equal(0, scope.HeldLeases);
        Assert.Equal(Count, rig.Request.Opens);
        Assert.All(flows.Done, done => Assert.True(done.IsCompletedSuccessfully));
    }

    [Fact(DisplayName = "the Background lane under its own limit is not delayed by a saturated Request lane, and waits only for its own")]
    public async Task The_background_lane_has_its_own_limit()
    {
        var rig = Rig(request: 2, background: 1);
        var requests = AdmissionFlows.Start(rig, DbLaneKind.Request, 5, out var requestScope);
        using var _ = requestScope;
        Assert.Equal(2, requestScope.HeldLeases);

        var background = AdmissionFlows.Start(rig, DbLaneKind.Background, 3, out var backgroundScope);
        using var __ = backgroundScope;

        Assert.Equal([0], background.Order);
        Assert.False(background.Admitted(1).IsCompleted);
        Assert.False(background.Admitted(2).IsCompleted);
        Assert.Equal(1, backgroundScope.HeldLeases);
        background.Release(0);
        await background.Admitted(1).Within();
        background.Release(1);
        await background.Admitted(2).Within();
        Assert.Equal(2, requestScope.HeldLeases);
        Assert.Equal([0, 1], requests.Order);
        background.ReleaseAll();
        requests.ReleaseAll();
        await Task.WhenAll(requests.Done.Concat(background.Done)).Within();
    }

    [Fact(DisplayName = "a limit of 1 serialises: the second flow waits until the first gives its connection back, then runs")]
    public async Task A_limit_of_one_serialises()
    {
        var rig = Rig(1);

        var flows = AdmissionFlows.Start(rig, DbLaneKind.Request, 3, out var scope);
        using var _ = scope;

        Assert.Equal([0], flows.Order);
        Assert.Equal(1, rig.Request.Opens);
        flows.Release(0);
        await flows.Admitted(1).Within();
        Assert.Equal(2, rig.Request.Opens);
        flows.ReleaseAll();
        await Task.WhenAll(flows.Done).Within();
        Assert.Equal([0, 1, 2], flows.Order);
        Assert.Equal(1, scope.PeakLeases);
    }
}
