// Provenance (section 803.8): ORML-280, FULL, round 1. Reviewer-authored source, placed unchanged except for the header line and the namespace line.
using System;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.ColumnExpressions;

// ATTACK S7: an ordinary decimal read from a JSON document compares at the cost of a plain decimal text.
public sealed class AttackJsonDecimalCompareAllocationTests
{
    [Fact(DisplayName = "ATTACK S7 a JSON-read decimal compares without per-call allocation", Skip = "HELD (section 803.8): ORML-524 owes an allocation-free decimal collation for a JSON-read text (ORML-280 FULL round 1, finding R3-06, attempt S7)")]
    public void A_json_read_decimal_compares_without_per_call_allocation()
    {
        var jsonLeft = SqliteJsonInput.NumericText("1.5");
        var jsonRight = SqliteJsonInput.NumericText("2");
        Assert.NotNull(jsonLeft);
        Assert.NotNull(jsonRight);
        const int calls = 100_000;
        var plainBytes = AllocatedBy(() => SqliteDecimal.Compare("1.5", "2"), calls);
        var jsonBytes = AllocatedBy(() => SqliteDecimal.Compare(jsonLeft!, jsonRight!), calls);
        Assert.True(plainBytes < 1_000_000, $"control: plain decimal texts allocated {plainBytes} bytes");
        Assert.True(jsonBytes < 1_000_000, $"json-read texts allocated {jsonBytes} bytes over {calls} compares");
    }

    private static long AllocatedBy(Action action, int calls)
    {
        for (var i = 0; i < 1000; i++) action();
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < calls; i++) action();
        return GC.GetAllocatedBytesForCurrentThread() - before;
    }
}
