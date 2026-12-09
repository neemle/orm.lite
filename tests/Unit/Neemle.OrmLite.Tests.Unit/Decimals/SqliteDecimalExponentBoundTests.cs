// Provenance (section 803.8): ORML-280 FULL round 2, reviewer proposal R4-05
// (ReviewerDocumentedLimitsTests.The_collation_orders_ an_exponent_beyond_10_to_the_17_by_value_as_the_docs_say,
// tests/Unit/.../ColumnExpressions/ReviewerDocumentedLimitsTests.cs on origin/orm-audit/orml-280-r4-held, which
// asserted the old wording "whatever the exponent"). Rewritten to the stated 10^17 bound by ORML-528: the test of the
// old wording is not taken, its three other facts are pinned by SqliteDecimalExtremesTests.
using System.Numerics;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.Decimals;

// ORML-528 on the Unit tier: the decimal collation reads an exponent whose absolute value exceeds 10^17 as 10^17
// (negative: -10^17), so two texts that differ only beyond that bound compare equal or by their digits; below the bound
// they compare by value. The JSON reader never hands the collation such an exponent: it refuses an exponent above
// int.MaxValue / 2, far below the bound, and the two constants are linked here so that raising one cannot pass unseen.
// Every expected value is stated from the rule of the docs, or computed below with BigInteger from the exponent text,
// never read back from Compare.
public sealed class SqliteDecimalExponentBoundTests
{
    private static readonly BigInteger Bound = BigInteger.Pow(10, 17);

    [Fact(DisplayName = "ORML-528 the reader limit of an exponent is below the bound at which the collation clamps")]
    public void The_reader_limit_is_below_the_collation_bound()
    {
        long reader = SqliteJsonInput.MaxExponent;
        long bound = SqliteDecimal.ExponentBound;

        Assert.True(reader < bound);
        Assert.Equal(Bound, new BigInteger(bound));
    }

    [Theory(DisplayName = "ORML-528 up to the bound texts are still ordered by their exponent")]
    [InlineData("1e100000000000000000", "1e99999999999999999", 1)]
    [InlineData("1e99999999999999999", "1e100000000000000000", -1)]
    [InlineData("-1e100000000000000000", "-1e99999999999999999", -1)]
    [InlineData("1e-99999999999999999", "1e-100000000000000000", 1)]
    [InlineData("1e-100000000000000000", "1e-99999999999999999", -1)]
    public void At_the_bound_the_order_is_by_value(string left, string right, int expected) =>
        Assert.Equal(expected, Math.Sign(SqliteDecimal.Compare(left, right)));

    [Theory(DisplayName = "ORML-528 beyond the bound an exponent counts as the bound: equal, or ordered by the digits")]
    [InlineData("1e100000000000000001", "1e100000000000000000", 0)]
    [InlineData("1e100000000000000000", "1e100000000000000001", 0)]
    [InlineData("1e-100000000000000001", "1e-100000000000000000", 0)]
    [InlineData("1e100000000000000002", "9e100000000000000001", -1)]
    [InlineData("9e100000000000000001", "1e100000000000000002", 1)]
    [InlineData("-1e100000000000000002", "-9e100000000000000001", 1)]
    public void Beyond_the_bound_the_exponent_is_the_bound(string left, string right, int expected) =>
        Assert.Equal(expected, Math.Sign(SqliteDecimal.Compare(left, right)));

    [Theory(DisplayName = "ORML-528 the reader hands the collation no exponent of that size")]
    [InlineData("1e100000000000000000")]
    [InlineData("0e100000000000000000")]
    [InlineData("1e-100000000000000000")]
    [InlineData("0e-100000000000000000")]
    public void The_reader_reads_no_exponent_beyond_its_limit(string member) =>
        Assert.Null(SqliteJsonInput.NumericText(member));

    // The order the rule states, from the exponent text: each exponent is read as min(|e|, 10^17) with its sign, the
    // larger exponent is the larger magnitude, equal exponents are ordered by the digit, and a negative number reverses
    // it.
    private static int Expected(string leftDigit, string leftExponent, string rightDigit, string rightExponent)
    {
        var left = BigInteger.Min(BigInteger.Parse(leftExponent), Bound);
        var right = BigInteger.Min(BigInteger.Parse(rightExponent), Bound);
        var byExponent = left.CompareTo(right);
        return byExponent != 0 ? byExponent : Math.Sign(string.CompareOrdinal(leftDigit, rightDigit));
    }

    [Fact(DisplayName = "ORML-528 around the bound the order is that of the clamped exponents, then of the digits")]
    public void Around_the_bound_the_order_follows_the_rule()
    {
        string[] exponents = ["99999999999999998", "99999999999999999", "100000000000000000", "100000000000000001",
            "100000000000000002", "1000000000000000000", "99999999999999999999999"];
        string[] digits = ["1", "5", "9"];
        foreach (var (ld, le, rd, re) in from ld in digits from le in exponents from rd in digits from re in exponents
                     select (ld, le, rd, re))
        {
            var expected = Expected(ld, le, rd, re);

            Assert.True(
                expected == Math.Sign(SqliteDecimal.Compare(ld + "e" + le, rd + "e" + re)),
                $"{ld}e{le} against {rd}e{re}");
            Assert.True(
                -expected == Math.Sign(SqliteDecimal.Compare("-" + ld + "e" + le, "-" + rd + "e" + re)),
                $"-{ld}e{le} against -{rd}e{re}");
        }
    }
}
