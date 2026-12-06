namespace Neemle.OrmLite.Tests.Unit.TestSupport;

// ORML-511 (ARCH D7): tests/Common/SqlName.cs quotes the role name and the password of the privilege-gate test. Every
// expectation is typed by hand from the PostgreSQL quoting rules (a double quote doubles inside an identifier, a single
// quote doubles inside a string literal) and is never produced by the helper.
public sealed class SqlNameTests
{
    [Theory(DisplayName = "an identifier is wrapped in double quotes and each inner double quote is doubled")]
    [InlineData("plain", "\"plain\"")]
    [InlineData("a\"b", "\"a\"\"b\"")]
    [InlineData("\"", "\"\"\"\"")]
    [InlineData("it's", "\"it's\"")]
    [InlineData("", "\"\"")]
    public void Quote_wraps_and_doubles_the_double_quote(string identifier, string expected) =>
        Assert.Equal(expected, SqlName.Quote(identifier));

    [Theory(DisplayName = "a literal is wrapped in single quotes and each inner single quote is doubled")]
    [InlineData("x", "'x'")]
    [InlineData("o'k", "'o''k'")]
    [InlineData("'", "''''")]
    [InlineData("say \"hi\"", "'say \"hi\"'")]
    [InlineData("", "''")]
    public void Literal_wraps_and_doubles_the_single_quote(string text, string expected) =>
        Assert.Equal(expected, SqlName.Literal(text));

    [Fact(DisplayName = "an identifier or a literal with a NUL is refused")]
    public void A_nul_is_refused_by_both()
    {
        Assert.Throws<ArgumentException>(() => SqlName.Quote("a\0b"));
        Assert.Throws<ArgumentException>(() => SqlName.Literal("a\0b"));
    }

    [Fact(DisplayName = "the refusal does not echo the refused text")]
    public void The_refusal_does_not_repeat_the_value()
    {
        var error = Assert.Throws<ArgumentException>(() => SqlName.Literal("secret-value\0"));

        Assert.DoesNotContain("secret-value", error.Message, StringComparison.Ordinal);
    }
}
