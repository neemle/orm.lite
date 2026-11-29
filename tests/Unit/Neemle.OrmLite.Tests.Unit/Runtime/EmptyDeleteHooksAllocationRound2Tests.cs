// §803 FULL proposal (ORML-119/120/121/127, FULL, round 2); placed unchanged except mechanical fixes for QA execution.
using System;
using System.Threading.Tasks;
using Neemle.OrmLite;
using Neemle.OrmLite.Tests.Unit.Doubles;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Runtime;

public sealed class EmptyDeleteHooksAllocationRound2Tests
{
    private sealed class Entity { }

    [Fact]
    public async Task Empty_delete_hooks_should_not_allocate_key_snapshots()
    {
        await using var db = new FakeDatabase().Context();
        object?[] key = [1L];

        for (var i = 0; i < 128; i++)
        {
            await OrmSubscribers.BeforeDeleteAsync<Entity>(db, key);
            await OrmSubscribers.AfterDeleteAsync<Entity>(db, key, 1);
        }

        const int calls = 4096;
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < calls; i++)
        {
            await OrmSubscribers.BeforeDeleteAsync<Entity>(db, key);
            await OrmSubscribers.AfterDeleteAsync<Entity>(db, key, 1);
        }
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        // Allows overhead while rejecting two unused snapshots per delete.
        Assert.InRange(allocated, 0L, 64L * calls);
    }
}
