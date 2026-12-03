using Neemle.OrmLite.Tests.Unit.Exclusive;

namespace Neemle.OrmLite.Tests.Unit.Admission;

// ORML-142 S07 (AC-142-07): the Ops lane and the exclusive scope's own connection are never admitted, so maintenance is
// never stuck behind a full queue; and the ORML-141 gate comes before the queue: a caller that arrives while a scope is
// held waits at the gate holding no ticket and no slot, and goes into the queue when the scope ends. The gate lets its waiters
// go together, so the order they reach the queue in is theirs to race for (the gate is ORML-141's and keeps no arrival
// order); from the queue on they run one at a time.
public sealed class AdmissionLaneOrderTests
{
    private static GateRig Rig(bool exclusive = false) => GateRig.Of(exclusive: exclusive, options: o =>
    {
        o.Admission.Request.MaxActive = 1;
        o.Admission.Background.MaxActive = 1;
    });

    [Fact(DisplayName = "with the Request slot held and waiters queued, a checkpoint and an Ops-lane read complete without waiting")]
    public async Task Maintenance_and_ops_reads_do_not_wait_for_the_queue()
    {
        var rig = Rig();
        var flows = AdmissionFlows.Start(rig, DbLaneKind.Request, 4, out var scope);
        using var _ = scope;
        Assert.Equal([0], flows.Order);

        var checkpoint = await rig.Maintenance.CheckpointAsync().Within();
        using (DbLane.Enter(DbLaneKind.Ops))
        {
            var read = rig.DataSource.OpenConnectionAsync();
            Assert.True(read.IsCompleted, "an Ops-lane read waited for the queue");
            await (await read).DisposeAsync();
        }

        Assert.Equal(MaintenanceStatus.Completed, checkpoint.Status);
        Assert.Equal([0], flows.Order);
        flows.ReleaseAll();
        await Task.WhenAll(flows.Done).Within();
    }

    [Fact(DisplayName = "the Ops lane is not admitted even when the Background limit is exhausted")]
    public async Task The_ops_lane_ignores_the_background_limit()
    {
        var rig = Rig();
        var flows = AdmissionFlows.Start(rig, DbLaneKind.Background, 2, out var scope);
        using var _ = scope;

        using (DbLane.Enter(DbLaneKind.Ops))
        {
            var read = rig.DataSource.OpenConnectionAsync();
            Assert.True(read.IsCompleted);
            await (await read).DisposeAsync();
        }

        flows.ReleaseAll();
        await Task.WhenAll(flows.Done).Within();
    }

    [Theory(DisplayName = "the exclusive scope's own connection is opened at once while every slot is taken, then the acquisition waits for the holders")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_scope_connection_is_not_admitted(bool exclusiveSource)
    {
        var rig = Rig(exclusiveSource);
        var requests = AdmissionFlows.Start(rig, DbLaneKind.Request, 2, out var requestScope);
        using var _ = requestScope;
        var backgrounds = AdmissionFlows.Start(rig, DbLaneKind.Background, 2, out var backgroundScope);
        using var __ = backgroundScope;

        var acquiring = rig.Maintenance.AcquireExclusiveAsync();

        Assert.Equal(1, exclusiveSource ? rig.Exclusive!.Opens : rig.Ops.Opens);
        await Wait.StaysPending(acquiring);
        requests.ReleaseAll();
        backgrounds.ReleaseAll();
        await Task.WhenAll(requests.Done.Concat(backgrounds.Done)).Within();
        await (await acquiring.Within()).DisposeAsync();
    }

    [Fact(DisplayName = "while a scope is held, callers wait at the gate and open nothing, and when it is disposed they enter the queue and run one at a time and all complete with nothing held")]
    public async Task Callers_wait_at_the_gate_then_enter_the_queue_in_order()
    {
        var rig = Rig();
        var scope = await rig.Maintenance.AcquireExclusiveAsync().Within();

        var flows = AdmissionFlows.Start(rig, DbLaneKind.Request, 4, out var lane);
        using var _ = lane;

        Assert.Equal(0, rig.Request.Opens);
        Assert.Empty(flows.Order);
        Assert.All(Enumerable.Range(0, 4), i => Assert.False(flows.Admitted(i).IsCompleted));
        await Wait.StaysPending(flows.Done[0]);
        await scope.DisposeAsync();
        // The callers are let go of the raised gate together and race for the queue, so which one is first is not theirs
        // to choose; from there the queue admits them one at a time: each waits until the one before it gives its place back.
        var seen = new HashSet<int>();
        var order = new List<int> { await flows.NextAdmittedAsync(seen) };
        for (var i = 0; i < 3; i++)
        {
            Assert.Equal(order.Count, flows.Order.Count);
            flows.Release(order[^1]);
            order.Add(await flows.NextAdmittedAsync(seen));
        }
        flows.ReleaseAll();
        await Task.WhenAll(flows.Done).Within();

        Assert.Equal([0, 1, 2, 3], flows.Order.Order());
        Assert.Equal(order, flows.Order);
        Assert.Equal(1, lane.PeakLeases);
        await AdmissionAsserts.SlotIsFreeAsync(rig);
    }
}
