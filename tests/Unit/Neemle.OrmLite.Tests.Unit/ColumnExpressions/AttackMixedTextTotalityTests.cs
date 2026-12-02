// Provenance (section 803.8): ORML-280, FULL, round 1 (reviewer proposal, block 1; placed unchanged except for this header).
using System.Globalization;
using System.Numerics;
using Neemle.OrmLite.Sqlite;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.ColumnExpressions;

// Attack: SqliteDecimal.Compare must be a total preorder over every text the collation can meet. Numbers are ordered by value
// while a text that is no number is ordered ordinally (SqliteDecimal.cs:67), so the two orders can be mixed in one sort.
public sealed class AttackMixedTextTotalityTests
{
    private static readonly string[] Texts =
    [
        "9", "10", "2", "1", "1.0", "1-", "-1", "+1", "5 kg", "2x", "", "abc", "1e0", "1e10001", "-0.5",
    ];

    // Independent oracle: a plain decimal text as an exact rational mantissa / 10^scale.
    private static (BigInteger Mantissa, int Scale) Exact(string text)
    {
        var sign = text.StartsWith('-') ? -1 : 1;
        var body = text.TrimStart('+', '-');
        var point = body.IndexOf('.');
        var digits = point < 0 ? body : body.Remove(point, 1);
        var scale = point < 0 ? 0 : body.Length - point - 1;
        return (sign * BigInteger.Parse(digits, CultureInfo.InvariantCulture), scale);
    }

    private static int Truth((BigInteger Mantissa, int Scale) a, (BigInteger Mantissa, int Scale) b) =>
        Math.Sign((a.Mantissa * BigInteger.Pow(10, b.Scale)).CompareTo(b.Mantissa * BigInteger.Pow(10, a.Scale)));

    [Fact]
    public void Plain_numbers_compare_by_exact_value()
    {
        string[] numbers = ["9", "10", "2", "1", "1.0", "-1", "+1", "-0.5", "0", "-0", "123456789012345678901234567890123", "0.000000000000000000000000000001"];
        foreach (var a in numbers)
            foreach (var b in numbers)
                Assert.Equal(Truth(Exact(a), Exact(b)), Math.Sign(SqliteDecimal.Compare(a, b)));
    }

    [Fact(Skip = "HELD (section 803.8): ORML-504 owes the fix; routing record comment 783e416e-80ea-4bb6-816e-efb88f2f298b on ORML-504 (ORML-280 FULL pass on head 3b99bf3b, round 1, finding R4-01)")]
    public void Named_cycle_9_10_5kg_is_not_an_order()
    {
        var cycle = SqliteDecimal.Compare("9", "10") < 0
            && SqliteDecimal.Compare("10", "5 kg") < 0
            && SqliteDecimal.Compare("5 kg", "9") < 0;
        Assert.False(cycle, "9 < 10 by value, 10 < '5 kg' and '5 kg' < 9 by ordinal text: a cycle, so the collation is no total order");
    }

    [Fact(Skip = "HELD (section 803.8): ORML-504 owes the fix; routing record comment 783e416e-80ea-4bb6-816e-efb88f2f298b on ORML-504 (ORML-280 FULL pass on head 3b99bf3b, round 1, finding R4-01)")]
    public void Compare_is_transitive_over_mixed_texts()
    {
        var failures = new List<string>();
        foreach (var a in Texts)
            foreach (var b in Texts)
                foreach (var c in Texts)
                    if (SqliteDecimal.Compare(a, b) < 0 && SqliteDecimal.Compare(b, c) < 0 && SqliteDecimal.Compare(a, c) >= 0)
                        failures.Add($"'{a}' < '{b}' < '{c}' but not '{a}' < '{c}'");
        Assert.Empty(failures);
    }

    [Fact(Skip = "HELD (section 803.8): ORML-504 owes the fix; routing record comment 783e416e-80ea-4bb6-816e-efb88f2f298b on ORML-504 (ORML-280 FULL pass on head 3b99bf3b, round 1, finding R4-01)")]
    public void Texts_equal_under_the_collation_are_ordered_alike_against_every_text()
    {
        var failures = new List<string>();
        foreach (var a in Texts)
            foreach (var b in Texts)
            {
                if (SqliteDecimal.Compare(a, b) != 0) continue;
                foreach (var c in Texts)
                    if (Math.Sign(SqliteDecimal.Compare(a, c)) != Math.Sign(SqliteDecimal.Compare(b, c)))
                        failures.Add($"'{a}' == '{b}' but '{a}' vs '{c}' and '{b}' vs '{c}' differ");
            }
        Assert.Empty(failures);
    }
}
