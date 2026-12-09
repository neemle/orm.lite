using System.Runtime.CompilerServices;
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Unit.RowHistory;

public sealed class RowHistoryBuilderAllocationTests
{
    private const int Calls = 1024;

    private static EntityDescriptor Soft() =>
        EntityDescriptor.Of("global::T.Doc", "docs", true)
            .Property("Id", "id", ColumnType.Uuid, false, true)
            .Property("DeletedAt", "deleted_at", ColumnType.Timestamp, true, false)
            .SoftDelete("DeletedAt", "deleted_at", "doc");

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long ThroughBuilder(EntityDescriptor descriptor)
    {
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < Calls; i++) descriptor.History(i % 2 == 0 ? RowHistoryMode.Off : RowHistoryMode.Orm);
        return GC.GetAllocatedBytesForCurrentThread() - before;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static long ByDirectCopy(SoftDeletion soft, SoftDeletion[] kept)
    {
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < Calls; i++) kept[i] = soft with { Mode = i % 2 == 0 ? RowHistoryMode.Off : RowHistoryMode.Orm };
        return GC.GetAllocatedBytesForCurrentThread() - before;
    }

    [Fact(DisplayName = "ORML-619 H4 History(mode) allocates the one record copy and nothing else: no closure and no delegate")]
    public void The_builder_allocates_no_more_than_a_direct_copy()
    {
        var descriptor = Soft();
        var kept = new SoftDeletion[Calls];
        ThroughBuilder(descriptor);
        ByDirectCopy(descriptor.Soft!, kept);

        var builder = ThroughBuilder(descriptor);
        var direct = ByDirectCopy(descriptor.Soft!, kept);

        Assert.True(direct > 0);
        Assert.True(builder - direct < Calls, "the builder allocated " + builder + " bytes, a direct copy " + direct);
    }
}
