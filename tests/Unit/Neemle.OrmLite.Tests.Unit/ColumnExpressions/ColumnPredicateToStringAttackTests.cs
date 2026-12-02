// Provenance (section 803.8): ORML-280, FULL, round 2. Reviewer-authored source, placed unchanged except for this header line.
using System.Diagnostics;

namespace Neemle.OrmLite.Tests.Unit.ColumnExpressions;

public sealed class ColumnPredicateToStringAttackTests
{
    private const int LargeStack = 256 * 1024 * 1024;

    private static ColumnPredicate[] Operands(int count) =>
        Enumerable.Range(0, count)
            .Select(i => ColumnPredicate.Equal(ColumnValue.Column("a"), ColumnValue.Integer(i)))
            .ToArray();

    private static double BestMilliseconds(Action work)
    {
        work();
        var best = double.MaxValue;
        for (var round = 0; round < 3; round++)
        {
            var watch = Stopwatch.StartNew();
            work();
            best = Math.Min(best, watch.Elapsed.TotalMilliseconds);
        }
        return best;
    }

    [Fact(DisplayName = "ATTACK-5 ToString of a left-nested And of 2000 operands takes under 3x the time of 1000 operands")]
    public void ToString_of_a_left_nested_and_is_linear_in_operands()
    {
        var small = ColumnPredicate.And(Operands(1000));
        var large = ColumnPredicate.And(Operands(2000));
        var smallMs = 0d;
        var largeMs = 0d;

        var thread = new Thread(() =>
        {
            smallMs = BestMilliseconds(() => small.ToString());
            largeMs = BestMilliseconds(() => large.ToString());
        }, LargeStack);
        thread.Start();
        thread.Join();

        Assert.True(largeMs < 3 * smallMs, $"ratio {largeMs / smallMs:F2}");
    }
}
