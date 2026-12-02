// Provenance (section 803.8): ORML-280, FULL, round 2 (reviewer proposal, placed unchanged except for this header).
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using Neemle.OrmLite.Sqlite;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.ColumnExpressions;

// Reviewer round 2, attempt R2-1. Number texts around the old exponent cap (10^10000), negative too, with leading zeros, fractions,
// zeros, and plain forms that take the decimal path. The oracle is built from the parts each text was written from (sign, digits,
// point, exponent) with BigInteger, never by parsing the text under test.
public sealed class ReviewerExponentCapTransitivityTests
{
    private sealed record Sample(string Text, int Sign, BigInteger Mantissa, long Scale);

    private static readonly (string Digits, int Point)[] Forms =
    [
        ("1", 0), ("2", 0), ("10", 1), ("125", 1), ("125", 2), ("99999", 2), ("12", 1), ("0", 0), ("100", 2),
    ];

    private static readonly long[] Exponents =
        [-10002, -10001, -10000, -9999, -9998, 0, 9998, 9999, 10000, 10001, 10002];

    // value = Sign * Mantissa * 10^Scale, written as sign, zeros, digits with a point inserted, then an optional exponent.
    private static Sample Make(string sign, int zeros, string digits, int point, long exponent, bool written)
    {
        var text = sign + new string('0', zeros) + digits.Insert(point, ".")
            + (written ? "e" + exponent.ToString(CultureInfo.InvariantCulture) : string.Empty);
        var mantissa = BigInteger.Parse(digits, CultureInfo.InvariantCulture);
        var signOfValue = mantissa.IsZero ? 0 : sign == "-" ? -1 : 1;
        return new Sample(text, signOfValue, mantissa, exponent - (digits.Length - point));
    }

    private static List<Sample> Samples()
    {
        var list = new List<Sample>
        {
            Make("", 0, "2", 0, 0, written: false),
            Make("", 0, "10", 1, 0, written: false),
            Make("-", 0, "2", 0, 0, written: false),
            Make("-", 0, "10", 1, 0, written: false),
            Make("+", 0, "7", 0, 0, written: false),
            Make("", 2, "5", 0, 0, written: false),
            Make("", 0, "0", 0, 0, written: false),
        };
        foreach (var (digits, point) in Forms)
            foreach (var sign in new[] { "", "-" })
                foreach (var zeros in new[] { 0, 3 })
                    foreach (var exponent in Exponents)
                        list.Add(Make(sign, zeros, digits, point, exponent, written: true));
        return list;
    }

    private static BigInteger Power(long n, Dictionary<long, BigInteger> cache)
    {
        if (!cache.TryGetValue(n, out var value)) cache[n] = value = BigInteger.Pow(10, checked((int)n));
        return value;
    }

    private static int ByValue(Sample a, Sample b, Dictionary<long, BigInteger> cache)
    {
        if (a.Sign != b.Sign) return a.Sign.CompareTo(b.Sign);
        if (a.Sign == 0) return 0;
        var low = Math.Min(a.Scale, b.Scale);
        var left = a.Mantissa * Power(a.Scale - low, cache);
        var right = b.Mantissa * Power(b.Scale - low, cache);
        return a.Sign * left.CompareTo(right);
    }

    [Fact]
    public void The_old_cap_example_is_ordered_by_value()
    {
        Assert.True(SqliteDecimal.Compare("2", "10") < 0);
        Assert.True(SqliteDecimal.Compare("10", "1e10001") < 0);
        Assert.True(SqliteDecimal.Compare("2", "1e10001") < 0);
        Assert.Equal(0, SqliteDecimal.Compare("1e10001", "10.0e10000"));
        Assert.True(SqliteDecimal.Compare("-1e10001", "-10") < 0);
        Assert.True(SqliteDecimal.Compare("1e-10001", "1e-9998") < 0);
    }

    [Fact]
    public void The_collation_is_antisymmetric_transitive_and_agrees_with_the_value_order_around_the_old_cap()
    {
        var samples = Samples();
        var n = samples.Count;
        var cache = new Dictionary<long, BigInteger>();
        var got = new int[n, n];
        var want = new int[n, n];
        for (var i = 0; i < n; i++)
            for (var j = 0; j < n; j++)
            {
                got[i, j] = Math.Sign(SqliteDecimal.Compare(samples[i].Text, samples[j].Text));
                want[i, j] = Math.Sign(ByValue(samples[i], samples[j], cache));
            }

        var failures = new List<string>();
        for (var i = 0; i < n && failures.Count < 50; i++)
            for (var j = 0; j < n && failures.Count < 50; j++)
            {
                if (got[i, j] != want[i, j])
                    failures.Add($"value order: '{samples[i].Text}' vs '{samples[j].Text}': collation {got[i, j]}, value {want[i, j]}");
                if (got[i, j] != -got[j, i])
                    failures.Add($"antisymmetry: '{samples[i].Text}' vs '{samples[j].Text}'");
            }

        for (var i = 0; i < n && failures.Count < 50; i++)
            for (var j = 0; j < n && failures.Count < 50; j++)
            {
                if (got[i, j] > 0) continue;
                for (var k = 0; k < n; k++)
                    if (got[j, k] <= 0 && got[i, k] > 0)
                        failures.Add($"transitivity: '{samples[i].Text}' <= '{samples[j].Text}' <= '{samples[k].Text}' but '{samples[i].Text}' > '{samples[k].Text}'");
            }

        Assert.True(failures.Count == 0, $"{failures.Count} violation(s):\n" + string.Join("\n", failures));
    }
}
