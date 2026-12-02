using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.ColumnExpressions;

// ORML-280 F-A on the Unit tier: the decimal collation of SQLite orders two texts as the numbers they spell, exactly, whatever
// their length or notation (a decimal holds 28 digits; a JSON number read as text may hold more, or be written with an
// exponent). A text that is no number falls back to the ordinal order of the texts.
public sealed class SqliteDecimalOrderTests
{
    public static TheoryData<string, string, int> Orders() => new()
    {
        { "9007199254740993", "9007199254740992", 1 },
        { "9007199254740992", "9007199254740993", -1 },
        { "9007199254740993", "9007199254740993", 0 },
        { "-9007199254740993", "-9007199254740992", -1 },
        { "12345678901234567890", "12345678901234567890.0", 0 },
        { "123456789012345678901234567890.5", "79228162514264337593543950335", 1 },
        { "123456789012345678901234567890.5", "123456789012345678901234567890.50", 0 },
        { "123456789012345678901234567890.5", "123456789012345678901234567890.6", -1 },
        { "0.1234567890123456789012345678901", "0.1234567890123456789012345678902", -1 },
        { "1e3", "1000", 0 },
        { "1E+3", "999.9", 1 },
        { "-1e2", "-99", -1 },
        { "1.5e-1", "0.15", 0 },
        { "25e-2", "0.3", -1 },
        { ".5", "0.50", 0 },
        { "+5", "5", 0 },
        { "9.5", "10.25", -1 },
        { "9.50", "9.5", 0 },
        { "-0", "0", 0 },
        { "1.0e-05", "0.5", -1 },
        { "1.0e-05", "0.00001", 0 },
        { "1.0e+20", "9.5", 1 },
        { "1.0e+30", "9.5", 1 },
        { "1.0e+30", "79228162514264337593543950335", 1 },
        { "-1.0e+20", "-9.5", -1 },
        { "-1.0e-05", "0", -1 },
        { "1.5e+0", "1.5", 0 },
        { "9.5", "1.0e+01", -1 },
        { "+123456789012345678901234567890", "123456789012345678901234567890", 0 },
        { "-123456789012345678901234567890", "+123456789012345678901234567890", -1 },
        { "1e10000", "1e9999", 1 },
        { "1e-10000", "1e-9999", -1 },
        { "123456789012345678901234567890.5", "123456789012345678901234567890.50", 0 },
    };

    [Theory(DisplayName = "ORML-280 F-A the decimal collation orders two number texts exactly, beyond 28 digits and with an exponent")]
    [MemberData(nameof(Orders))]
    public void Numbers_are_ordered_as_numbers(string left, string right, int expected)
    {
        Assert.Equal(expected, Math.Sign(SqliteDecimal.Compare(left, right)));
        Assert.Equal(-expected, Math.Sign(SqliteDecimal.Compare(right, left)));
    }

    [Theory(DisplayName = "ORML-280 F-A a text that is no number, or an exponent too large to expand, is ordered as text, and nothing throws")]
    [InlineData("abc", "abd", -1)]
    [InlineData("abc", "abc", 0)]
    [InlineData("x", "9.5", 1)]
    [InlineData("", "0", -1)]
    [InlineData("-", "0", -1)]
    [InlineData("1e", "1", 1)]
    [InlineData("1.2.3", "1.2", 1)]
    [InlineData("1.2.9", "1.25", -1)]
    [InlineData("123456789012345678901234567890.5.9", "123456789012345678901234567890.55", -1)]
    [InlineData("1e99999", "1", 1)]
    [InlineData("1e99999999999999999999", "1", 1)]
    [InlineData("1 ", "1", 1)]
    [InlineData("1e 2", "2", -1)]
    [InlineData("1e+ 2", "2", -1)]
    [InlineData("1e10001", "1e9999", -1)]
    [InlineData("1e-10001", "1e-9999", -1)]
    [InlineData("123456789012345678901234567890.5.5", "123456789012345678901234567890.5", 1)]
    [InlineData("12345678901234567890.1234567890.12", "12345678901234567890.1234567890", 1)]
    [InlineData("\u0663\u0663\u0663\u0663\u0663\u0663\u0663\u0663\u0663\u0663\u0663\u0663\u0663\u0663\u0663\u0663\u0663\u0663\u0663\u0663\u0663\u0663\u0663\u0663\u0663\u0663\u0663\u0663\u0663\u0663", "1", 1)]
    [InlineData("1\u0663", "1", 1)]
    public void Anything_else_is_ordinal(string left, string right, int expected) =>
        Assert.Equal(expected, Math.Sign(SqliteDecimal.Compare(left, right)));
}
