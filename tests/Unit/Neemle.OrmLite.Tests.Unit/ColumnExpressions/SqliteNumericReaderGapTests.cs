using System.Globalization;
using System.Numerics;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.ColumnExpressions;

public sealed class SqliteNumericReaderGapTests
{
    private const string Tiny = "0.00000000000000000000000000001";

    private const string TinyTwo = "0.00000000000000000000000000002";

    public static TheoryData<string, string, int> LongAgainstShort() => new()
    {
        { "0", Tiny, -1 },
        { Tiny, "0", 1 },
        { Tiny, TinyTwo, -1 },
        { TinyTwo, Tiny, 1 },
        { "1", Tiny, 1 },
        { Tiny, "1", -1 },
        { Tiny, Tiny + "0", 0 },
        { Tiny + "0", Tiny, 0 },
    };

    [Theory(DisplayName = "ORML-513 F-25 a plain text over 28 characters is ordered as its number, not rounded")]
    [MemberData(nameof(LongAgainstShort))]
    public void A_long_plain_text_is_not_rounded(string left, string right, int expected) =>
        Assert.Equal(expected, Math.Sign(SqliteDecimal.Compare(left, right)));

    [Fact(DisplayName = "ORML-513 F-26 underscores are no digits: 54501 hex digits in 109003 characters read")]
    public void Underscores_do_not_count_as_digits()
    {
        const int groups = 54500;
        var text = "0x1" + string.Concat(Enumerable.Repeat("_0", groups));
        var expected = (BigInteger.One << (4 * groups)).ToString(CultureInfo.InvariantCulture);

        Assert.True(text.Length > 108854);
        Assert.Equal(expected, SqliteJsonInput.NumericText(text));
        Assert.NotNull(SqliteJsonInput.Numeric(text));
    }

    [Fact(DisplayName = "ORML-513 F-26 a hex text of 108854 digits is above 10^131072 and reads as no number")]
    public void Digits_beyond_the_cap_read_as_missing()
    {
        const int zeros = 108853;
        var text = "0x1" + new string('0', zeros);

        Assert.True((BigInteger.One << (4 * zeros)) > BigInteger.Pow(10, 131072));
        Assert.Null(SqliteJsonInput.NumericText(text));
        Assert.Null(SqliteJsonInput.Numeric(text));
    }

    [Theory(DisplayName = "ORML-513 F-27 a member with a non-ASCII digit is no number in any reader")]
    [InlineData("\u0663")]
    [InlineData("1\u0663")]
    [InlineData("1.\u0663")]
    [InlineData("1e\u0663")]
    [InlineData("\uFF13")]
    public void A_non_ASCII_digit_is_not_a_number(string member)
    {
        Assert.Null(SqliteJsonInput.NumericText(member));
        Assert.Null(SqliteJsonInput.Numeric(member));
        Assert.Null(SqliteJsonInput.Float8(member));
    }

    [Theory(DisplayName = "ORML-513 F-27 an integer read of a non-ASCII digit is a format error, as int4in")]
    [InlineData("\u0663")]
    [InlineData("1\u0663")]
    public void A_non_ASCII_digit_is_not_an_integer(string member) =>
        Assert.Throws<FormatException>(() => SqliteJsonInput.Int32(member));

    [Theory(DisplayName = "ORML-513 F-27 the collation orders a non-ASCII digit text ordinally, not as a number")]
    [InlineData("\u0663", "10", 1)]
    [InlineData("10", "\u0663", -1)]
    [InlineData("1e\u0663", "1e2000", 1)]
    [InlineData("1e2000", "1e\u0663", -1)]
    public void A_non_ASCII_digit_is_ordered_ordinally(string left, string right, int expected)
    {
        Assert.Equal(expected, Math.Sign(string.CompareOrdinal(left, right)));
        Assert.Equal(expected, Math.Sign(SqliteDecimal.Compare(left, right)));
    }
}
