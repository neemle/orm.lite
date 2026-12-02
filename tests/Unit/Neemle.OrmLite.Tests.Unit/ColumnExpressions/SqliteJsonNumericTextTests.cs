using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.ColumnExpressions;

// ORML-280 F-17 on the Unit tier: the exact text a JSON member reads as when it is compared with a decimal on SQLite is the
// text of the number PostgreSQL reads, in every spelling it reads (surrounding spaces, underscores, 0x, 0o and 0b forms, an
// exponent), and null where it reads none, so the two providers agree on which members are numbers.
public sealed class SqliteJsonNumericTextTests
{
    [Theory(DisplayName = "ORML-280 F-17 a member reads as the exact text of the number it spells")]
    [InlineData("12", "12e0")]
    [InlineData(" 12 ", "12e0")]
    [InlineData("\t12\n", "12e0")]
    [InlineData("-12", "-12e0")]
    [InlineData("+5", "+5e0")]
    [InlineData("1_000", "1000e0")]
    [InlineData("1_0.0_1", "10.01e0")]
    [InlineData("0x10", "16")]
    [InlineData("0X1f", "31")]
    [InlineData("-0x10", "-16")]
    [InlineData("0o17", "15")]
    [InlineData("0b101", "5")]
    [InlineData("0x1_0", "16")]
    [InlineData("1e3", "1e3")]
    [InlineData("1.5E+3", "1.5e3")]
    [InlineData("1_0e1_0", "10e10")]
    [InlineData(".5", ".5e0")]
    [InlineData("5.", "5.e0")]
    [InlineData("9007199254740993", "9007199254740993e0")]
    [InlineData("5.00000000000000000000000000000000001", "5.00000000000000000000000000000000001e0")]
    public void A_number_has_its_text(string member, string expected) =>
        Assert.Equal(expected, SqliteJsonInput.NumericText(member));

    [Theory(DisplayName = "ORML-280 F-17 a member that is no number, NaN or an infinity has no exact text")]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("x")]
    [InlineData("12x")]
    [InlineData("1 2")]
    [InlineData("1__0")]
    [InlineData("_1")]
    [InlineData("1_")]
    [InlineData("1.2.3")]
    [InlineData("1e")]
    [InlineData("e5")]
    [InlineData("0x")]
    [InlineData("0xg")]
    [InlineData("NaN")]
    [InlineData("Infinity")]
    [InlineData("-inf")]
    [InlineData("1e99999999999")]
    public void Anything_else_has_none(string member) =>
        Assert.Null(SqliteJsonInput.NumericText(member));

    [Fact(DisplayName = "ORML-280 F-17 the function reads a number, a double and a missing value, and agrees with the double read on which members are numbers")]
    public void The_function_agrees_with_the_double_read()
    {
        Assert.Equal("5", SqliteJsonFunctions.NumericText(5L));
        Assert.Equal("1.5", SqliteJsonFunctions.NumericText(1.5));
        Assert.Null(SqliteJsonFunctions.NumericText(double.PositiveInfinity));
        Assert.Null(SqliteJsonFunctions.NumericText(DBNull.Value));
        Assert.Null(SqliteJsonFunctions.NumericText(null));

        foreach (var member in new[] { "12", " 12 ", "0x10", "1_000", "1e3", ".5", "x", "", "1.2.3", "NaN" })
        {
            var doubleRead = SqliteJsonFunctions.NumericValue(member);
            var exact = SqliteJsonFunctions.NumericText(member);
            Assert.Equal(doubleRead is null, exact is null);
        }
    }
}
