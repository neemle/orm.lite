// Provenance (section 803.8): ORML-280, FULL, round 1. Reviewer-authored source, placed unchanged except for the header line and the namespace line.
using System.Diagnostics;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.ColumnExpressions;

// ATTACK S4: a document can hold any number of fraction digits; one comparison of it must cost bounded time.
public sealed class AttackLongFractionCostTests
{
    [Fact(DisplayName = "ATTACK S4 one comparison of a number with a million fraction digits takes bounded time")]
    public void One_comparison_of_a_long_fraction_takes_bounded_time()
    {
        var text = SqliteJsonInput.NumericText("0." + new string('0', 1_000_000) + "1");
        Assert.NotNull(text);
        var watch = Stopwatch.StartNew();
        var sign = SqliteDecimal.Compare(text!, "0");
        watch.Stop();
        Assert.True(sign > 0);
        Assert.True(watch.ElapsedMilliseconds < 2000, $"one compare took {watch.ElapsedMilliseconds} ms");
    }
}
