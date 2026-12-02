using Neemle.OrmLite.Tests.Unit.Exclusive;

namespace Neemle.OrmLite.Tests.Unit.Admission;

internal static class AdmissionAsserts
{
    // The next caller of the lane is admitted at once (no slot is held), and no gate ticket is held either: an exclusive
    // acquisition is granted at once. What they take goes back.
    internal static async Task SlotIsFreeAsync(GateRig rig, DbLaneKind lane = DbLaneKind.Request)
    {
        using var _ = DbLane.Enter(lane);
        var open = rig.DataSource.OpenConnectionAsync();
        Assert.True(open.IsCompleted, "the slot was not returned: the next caller waits");
        await (await open).DisposeAsync();
        var acquire = rig.Maintenance.AcquireExclusiveAsync();
        Assert.True(acquire.IsCompleted, "a gate ticket was not returned");
        await (await acquire).DisposeAsync();
    }
}
