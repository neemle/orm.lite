// Provenance (section 803.8): ORML-280, FULL, round 1. Reviewer-authored source, placed unchanged except for the header line and the namespace line.
using System.Diagnostics;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.ColumnExpressions;

// ATTACK S8: a long decimal IN list renders in time linear in its length.
public sealed class AttackDecimalInListRenderTests
{
    [Fact(DisplayName = "ATTACK S8 a fifty-thousand-item decimal IN list renders in bounded time")]
    public void A_long_decimal_in_list_renders_in_bounded_time()
    {
        var items = new ColumnValue[50_000];
        for (var i = 0; i < items.Length; i++) items[i] = ColumnValue.Decimal(i);
        var predicate = ColumnPredicate.In(ColumnValue.Column("a"), items);
        var watch = Stopwatch.StartNew();
        var sql = SqliteProvider.Instance.CreateSerializer().Fragment(predicate.ToNode());
        watch.Stop();
        Assert.Contains("'49999'", sql, StringComparison.Ordinal);
        Assert.True(watch.ElapsedMilliseconds < 2000, $"render took {watch.ElapsedMilliseconds} ms");
    }
}
