using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.ColumnExpressions;

// ORML-523: a JSON member read as a number costs time linear in its digits, and the integer read refuses a text no int can hold
// before it builds any number. The budgets are generous multiples of the measured linear cost (a few ms) and far below the
// quadratic one (about 1.3 s for 100000 hexadecimal digits on CI).
public sealed class SqliteJsonReadCostTests
{
    private const long NumericBudgetMilliseconds = 250;

    private const int SizeRatio = 8;

    private const int WideSizeRatio = 32;

    private const int ReadsPerSample = 8;

    private const int Samples = 5;

    private const int MaxSamples = 40;

    private const int LinearGrowthBound = 4;

    private const int OwnTimeBound = 2;

    private const long IntegerBudgetMilliseconds = 1000;

    [Theory(DisplayName = "ORML-523 AC1 a long 0x, 0o or 0b member reads as a number in linear time")]
    [InlineData("0x", 'f', 100_000)]
    [InlineData("0o", '7', 100_000)]
    [InlineData("0b", '1', 100_000)]
    public void A_long_non_decimal_member_reads_quickly(string prefix, char digit, int count)
    {
        var text = prefix + new string(digit, count);
        var shorter = prefix + new string(digit, count / SizeRatio);
        var shortest = prefix + new string(digit, count / WideSizeRatio);
        var bitsPerDigit = prefix switch { "0x" => 4, "0o" => 3, _ => 1 };
        var own = (BigInteger.One << (bitsPerDigit * count)) - 1;
        var shorterReads = TimeSpan.MaxValue;
        var shortestReads = TimeSpan.MaxValue;
        var reads = TimeSpan.MaxValue;
        var exactText = TimeSpan.MaxValue;
        var ownText = TimeSpan.MaxValue;
        double? number = null;
        string? exact = null;
        string? expected = null;
        bool LinearRead() => reads < shorterReads * LinearGrowthBound && reads < shortestReads * LinearGrowthBound;
        bool OwnCostText() => exactText < (ownText + reads / ReadsPerSample) * OwnTimeBound;
        for (var sample = 0; sample < MaxSamples && (sample < Samples || !LinearRead() || !OwnCostText()); sample++)
        {
            shorterReads = Fastest(shorterReads, () =>
            {
                for (var i = 0; i < ReadsPerSample * SizeRatio; i++) SqliteJsonInput.Numeric(shorter);
            });
            shortestReads = Fastest(shortestReads, () =>
            {
                for (var i = 0; i < ReadsPerSample * WideSizeRatio; i++) SqliteJsonInput.Numeric(shortest);
            });
            reads = Fastest(reads, () =>
            {
                for (var i = 0; i < ReadsPerSample; i++) number = SqliteJsonInput.Numeric(text);
            });
            exactText = Fastest(exactText, () => exact = SqliteJsonInput.NumericText(text));
            ownText = Fastest(ownText, () => expected = own.ToString(CultureInfo.InvariantCulture));
        }
        Assert.True(LinearRead(),
            $"{ReadsPerSample} reads of {count} digits after {reads.TotalMilliseconds} ms, " +
            $"{ReadsPerSample * SizeRatio} reads of {count / SizeRatio} digits after {shorterReads.TotalMilliseconds} ms, " +
            $"{ReadsPerSample * WideSizeRatio} reads of {count / WideSizeRatio} digits after {shortestReads.TotalMilliseconds} ms");
        Assert.True(OwnCostText(),
            $"exact text after {exactText.TotalMilliseconds} ms, .NET's own text after {ownText.TotalMilliseconds} ms");
        Assert.NotNull(number);
        Assert.Equal(expected, exact);
    }

    private static TimeSpan Fastest(TimeSpan fastest, Action run)
    {
        var start = Stopwatch.GetTimestamp();
        run();
        var elapsed = Stopwatch.GetElapsedTime(start);
        return elapsed < fastest ? elapsed : fastest;
    }

    [Fact(DisplayName = "ORML-523 AC1 a long 0x member costs no more in Float8 than in Numeric")]
    public void A_long_hexadecimal_member_reads_quickly_as_float8()
    {
        var text = "0x" + new string('f', 100_000);
        var watch = Stopwatch.StartNew();
        var number = SqliteJsonInput.Float8(text);
        watch.Stop();
        Assert.True(watch.ElapsedMilliseconds < NumericBudgetMilliseconds, $"read after {watch.ElapsedMilliseconds} ms");
        Assert.True(number is null || double.IsPositiveInfinity(number.Value) || number > 0);
    }

    [Theory(DisplayName = "ORML-523 AC2 the integer read refuses a long text before it builds a number")]
    [InlineData("", '9', 300_000)]
    [InlineData("0x", 'f', 300_000)]
    [InlineData("0o", '7', 300_000)]
    [InlineData("0b", '1', 300_000)]
    [InlineData("-", '9', 300_000)]
    [InlineData("-0x", 'f', 300_000)]
    public void A_long_integer_text_is_refused_quickly(string prefix, char digit, int count)
    {
        var text = prefix + new string(digit, count);
        var watch = Stopwatch.StartNew();
        var error = Assert.Throws<OverflowException>(() => SqliteJsonInput.Int32(text));
        watch.Stop();
        Assert.True(watch.ElapsedMilliseconds < IntegerBudgetMilliseconds, $"refused after {watch.ElapsedMilliseconds} ms");
        Assert.True(error.Message.Length < 200, $"the refusal carries {error.Message.Length} characters");
    }

    [Fact(DisplayName = "ORML-523 AC2 a syntax refusal of a long text does not carry the whole text")]
    public void A_long_malformed_text_is_refused_with_a_bounded_message()
    {
        var text = new string('9', 300_000) + "x";
        var error = Assert.Throws<FormatException>(() => SqliteJsonInput.Int32(text));
        Assert.True(error.Message.Length < 200, $"the refusal carries {error.Message.Length} characters");
        Assert.StartsWith("invalid input syntax for type integer: \"9999", error.Message, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "ORML-523 AC2 AC4 the integer read keeps its result and its message for a text that is short")]
    [InlineData("12", 12)]
    [InlineData(" -12 ", -12)]
    [InlineData("+7", 7)]
    [InlineData("1_000", 1000)]
    [InlineData("2147483647", int.MaxValue)]
    [InlineData("-2147483648", int.MinValue)]
    [InlineData("0x7fffffff", int.MaxValue)]
    [InlineData("-0x80000000", int.MinValue)]
    [InlineData("0o17_7", 127)]
    [InlineData("0b1010", 10)]
    [InlineData("0x0000000000000000000000000000000000000000001f", 31)]
    [InlineData("000000000000000000000000000000000000000000000012", 12)]
    public void A_short_integer_text_reads_as_before(string text, int expected) =>
        Assert.Equal(expected, SqliteJsonInput.Int32(text));

    [Theory(DisplayName = "ORML-523 AC2 AC4 the integer read refuses as before")]
    [InlineData("2147483648", typeof(OverflowException), "value \"2147483648\" is out of range for type integer")]
    [InlineData("-2147483649", typeof(OverflowException), "value \"-2147483649\" is out of range for type integer")]
    [InlineData("0x80000000", typeof(OverflowException), "value \"0x80000000\" is out of range for type integer")]
    [InlineData("1_", typeof(FormatException), "invalid input syntax for type integer: \"1_\"")]
    [InlineData("0x", typeof(FormatException), "invalid input syntax for type integer: \"0x\"")]
    [InlineData("0xg", typeof(FormatException), "invalid input syntax for type integer: \"0xg\"")]
    [InlineData("1.5", typeof(FormatException), "invalid input syntax for type integer: \"1.5\"")]
    [InlineData("", typeof(FormatException), "invalid input syntax for type integer: \"\"")]
    public void A_short_integer_text_is_refused_as_before(string text, Type type, string message)
    {
        var error = Assert.ThrowsAny<Exception>(() => SqliteJsonInput.Int32(text));
        Assert.IsType(type, error);
        Assert.Equal(message, error.Message);
    }

    [Theory(DisplayName = "ORML-523 AC4 a non-decimal member reads as the number it spells")]
    [InlineData("0xff", "255")]
    [InlineData("0XFF", "255")]
    [InlineData("-0xff", "-255")]
    [InlineData("0o777", "511")]
    [InlineData("0O7_7", "63")]
    [InlineData("0b1_0", "2")]
    [InlineData("0B1010", "10")]
    [InlineData("0x0", "0")]
    [InlineData("0x00ff", "255")]
    [InlineData("0xffffffffffffffffffffff", "309485009821345068724781055")]
    [InlineData("0o7777777777777777777777", "73786976294838206463")]
    [InlineData("0b" + "11111111111111111111111111111111111111111111111111111111111111111111111111111111", "1208925819614629174706175")]
    public void A_non_decimal_member_reads_as_its_number(string text, string expected) =>
        Assert.Equal(expected, SqliteJsonInput.NumericText(text));

    [Theory(DisplayName = "ORML-523 AC4 a non-decimal member of a spelling no number has is no number")]
    [InlineData("0x")]
    [InlineData("0x1_")]
    [InlineData("0x1__0")]
    [InlineData("0o8")]
    [InlineData("0b2")]
    [InlineData("0xg")]
    [InlineData("0x 1")]
    public void A_malformed_non_decimal_member_is_no_number(string text) =>
        Assert.Null(SqliteJsonInput.NumericText(text));
}
