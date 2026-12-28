using System.Diagnostics;
using Neemle.OrmLite.Sqlite;
using Xunit.Abstractions;

namespace Neemle.OrmLite.Tests.Unit.ColumnExpressions;

public sealed class CostScaleProbeTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData("0x", 'f')]
    [InlineData("0o", '7')]
    [InlineData("0b", '1')]
    public void Probe(string prefix, char digit)
    {
        SqliteJsonInput.NumericText(prefix + new string(digit, 1000));
        foreach (var count in new[] { 6_250, 12_500, 25_000, 50_000, 100_000 })
        {
            var text = prefix + new string(digit, count);
            var read = Best(() => SqliteJsonInput.Numeric(text));
            var exact = Best(() => SqliteJsonInput.NumericText(text));
            output.WriteLine($"PROBE {Environment.Version} {prefix} {count} read={read:F3}ms exact={exact:F3}ms");
        }
    }

    private static double Best(Action action)
    {
        var best = double.MaxValue;
        for (var i = 0; i < 7; i++)
        {
            var watch = Stopwatch.StartNew();
            action();
            best = Math.Min(best, watch.Elapsed.TotalMilliseconds);
        }
        return best;
    }
}
