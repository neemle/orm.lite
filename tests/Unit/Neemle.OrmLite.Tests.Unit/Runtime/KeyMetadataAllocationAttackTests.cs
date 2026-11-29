// §803 FULL proposal (ORML-119/120/121/127, FULL, round 1); placed unchanged except mechanical fixes for QA execution.
using System;
using Neemle.OrmLite;
using Neemle.OrmLite.Nodes;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Runtime;

public sealed class KeyMetadataAllocationAttackTests
{
    [Fact]
    public void Unchanged_key_metadata_must_fit_the_allocation_budget()
    {
        var descriptor = EntityDescriptor.Of("Pair", "pairs", true)
            .Property("A", "a", ColumnType.Int32, false, true)
            .Property("B", "b", ColumnType.Int32, false, true)
            .CompositeKey("A", "B");

        for (var i = 0; i < 128; i++)
            GC.KeepAlive(descriptor.KeyColumns);

        const int reads = 4096;
        var before = GC.GetAllocatedBytesForCurrentThread();
        var count = 0;
        for (var i = 0; i < reads; i++)
            count += descriptor.KeyColumns.Count;
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal(2 * reads, count);
        Assert.InRange(allocated, 0L, 64L * reads);
    }
}
