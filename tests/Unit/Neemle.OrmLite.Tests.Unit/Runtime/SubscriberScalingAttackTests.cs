// §803 FULL proposal (ORML-119/120/121/127, FULL, round 1); placed unchanged except mechanical fixes for QA execution.
using System;
using System.Threading.Tasks;
using Neemle.OrmLite;
using Neemle.OrmLite.Tests.Unit.Doubles;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Runtime;

public sealed class SubscriberScalingAttackTests
{
    private sealed class Entity { }
    private sealed class Subscriber : IEntitySubscriber<Entity> { }

    private static async Task<long> AllocatedFor(int count)
    {
        await using var db = new FakeDatabase().Context();
        var subscriber = new Subscriber();

        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < count; i++)
            db.Subscribe<Entity>(subscriber);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        GC.KeepAlive(db);
        return allocated;
    }

    [Fact]
    public async Task Registration_copy_work_must_not_grow_quadratically()
    {
        _ = await AllocatedFor(128);
        var small = await AllocatedFor(1024);
        var large = await AllocatedFor(2048);

        Assert.True(
            large <= 3 * small,
            $"Doubling registrations allocated {small} -> {large} bytes.");
    }
}
