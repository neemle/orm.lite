using System.Globalization;
using System.Numerics;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.ColumnExpressions;

// ORML-522 (ORML-280 section 803 R3-01, R3-02, L-2, L-3, L-7) on the Unit tier: the reader of a JSON string member
// (SqliteJsonInput.NumericText) and the decimal collation (SqliteDecimal.Compare) agree at the extremes of a number. A text
// the reader hands over is ordered by its value whatever its exponent, and the reader reads a text as a number exactly where
// PostgreSQL reads it into numeric: at most 131072 digits before the point, at most 16383 after it, an exponent no larger than
// int.MaxValue / 2, leading zeros not counted, and the same limits for the 0x, 0o and 0b spellings.
public sealed class SqliteDecimalExtremesTests
{
    private static string Zeros(int count) => new('0', count);

    private static readonly BigInteger TenPow131072 = BigInteger.Pow(10, 131072);

    public static TheoryData<string, string, int> Orders() => new()
    {
        { "1e9999", "1e9998", 1 },
        { "1e10000", "1e9999", 1 },
        { "1e10001", "1e10000", 1 },
        { "1e10001", "1e9999", 1 },
        { "1e-9999", "1e-10000", 1 },
        { "1e-10000", "1e-10001", 1 },
        { "1e-10001", "1e-9999", -1 },
        { "1e20000", "1e19999", 1 },
        { "1e20000", "9.99e19999", 1 },
        { "1e20000", "10e19999", 0 },
        { "1.0e20000", "10e19999", 0 },
        { "0.5e10001", "5e10000", 0 },
        { "0.5e10001", "5e10001", -1 },
        { "1e131071", "1e131070", 1 },
        { "1e131071", "9" + "e131070", 1 },
        { "-1e20000", "-1e19999", -1 },
        { "-1e20000", "5", -1 },
        { "-1e-20000", "-5", 1 },
        { "-1e-20000", "0", -1 },
        { "1e-20000", "0", 1 },
        { "1e20000", "79228162514264337593543950335", 1 },
        { "1e-20000", "0.0000000000000000000000000001", -1 },
        { "0e1073741822", "0", 0 },
        { "0e1073741822", "1e-20000", -1 },
        { "0e1073741822", "-1e-20000", 1 },
        { "-0e5", "0", 0 },
        { "0.000e-7", "-0", 0 },
        { "1e1073741822", "1e1073741821", 1 },
        { "1e-1073741822", "1e-1073741821", -1 },
        { "1e99999999999999999999", "1e99999999999999", 1 },
        { "-1e99999999999999999999", "-1e99999999999999", -1 },
        { "1e-99999999999999999999", "1e-99999999999999", -1 },
        { "1e99999", "1", 1 },
        { "1e-99999", "1", -1 },
        { "1e99999999999999999999", "1", 1 },
        // An exponent beyond 10^17 is ordered as 10^17 (the one place the order is not the value's: no text the reader hands over has one).
        { "1e100000000000000000000", "1e999999999999999999", 0 },
        { "1e-99999999999999999999", "1", -1 },
        { "0001", "1", 0 },
        { "0001.5000", "1.5", 0 },
        { "000000000000000000000000000000001", "1", 0 },
        { "0.000000000000000000000000000000001e33", "1", 0 },
        { "12e0", "12", 0 },
        { "12.0e0", "12", 0 },
        { "123456789012345678901234567890e-10", "12345678901234567890.123456789", 0 },
        { "123456789012345678901234567890e-10", "12345678901234567890.1234567891", -1 },
        { "123456789012345678901234567890e-10", "12345678901234567890.123456789012345678901234567890", -1 },
        { "123456789012345678901234567890e-10", "12345678901234567890.1234567890", 0 },
    };

    [Theory(DisplayName = "ORML-522 R3-01 two number texts are ordered by value whatever their exponent, with nothing expanded")]
    [MemberData(nameof(Orders))]
    public void Numbers_are_ordered_by_value_at_every_exponent(string left, string right, int expected)
    {
        Assert.Equal(expected, Math.Sign(SqliteDecimal.Compare(left, right)));
        Assert.Equal(-expected, Math.Sign(SqliteDecimal.Compare(right, left)));
    }

    // An independent reading of the number a text spells (no code of the library): a mantissa and a power of ten.
    private static (BigInteger Mantissa, BigInteger Exponent) Spell(string text)
    {
        var s = text;
        var negative = s.StartsWith('-');
        if (s[0] is '+' or '-') s = s[1..];
        var e = s.IndexOfAny(['e', 'E']);
        var exponent = BigInteger.Zero;
        if (e >= 0)
        {
            exponent = BigInteger.Parse(s[(e + 1)..], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
            s = s[..e];
        }
        var point = s.IndexOf('.');
        var fraction = point >= 0 ? s.Length - point - 1 : 0;
        var mantissa = BigInteger.Parse(s.Replace(".", "", StringComparison.Ordinal), CultureInfo.InvariantCulture);
        return (negative ? -mantissa : mantissa, exponent - fraction);
    }

    private static int Oracle(string a, string b)
    {
        var (ma, ea) = Spell(a);
        var (mb, eb) = Spell(b);
        if (ma.IsZero || mb.IsZero) return ma.Sign.CompareTo(mb.Sign);
        var low = BigInteger.Min(ea, eb);
        return (ma * BigInteger.Pow(10, (int)(ea - low))).CompareTo(mb * BigInteger.Pow(10, (int)(eb - low)));
    }

    private static readonly string[] Pool =
    [
        "0", "-0", "0e5", "1", "-1", "2", "10", "9.99", "10.0", "0.5", "-0.5", ".5", "5.", "+7", "1e0", "1e1", "1e-1", "1e3", "1000",
        "1e9999", "1e10000", "1e10001", "1e20000", "9e10000", "0.9e10001", "-1e10000", "-1e10001", "-9e10000", "1e-9999", "1e-10000",
        "1e-10001", "1e-20000", "-1e-10001", "5e-10001", "12345678901234567890.1234567890123", "123456789012345678901234567890",
        "0.0000000000000000000000000001", "1.5e5000", "15e4999", "150e4998", "0.015e5002",
    ];

    [Fact(DisplayName = "ORML-522 R3-01 the decimal collation is a total preorder that agrees with an independent reading over a pool that crosses the old cap")]
    public void The_collation_agrees_with_the_value_and_is_transitive()
    {
        foreach (var x in Pool)
            foreach (var y in Pool)
            {
                var expected = Math.Sign(Oracle(x, y));
                Assert.True(expected == Math.Sign(SqliteDecimal.Compare(x, y)), $"{x} against {y}: value {expected}, collation {SqliteDecimal.Compare(x, y)}");
            }

        foreach (var x in Pool)
            foreach (var y in Pool)
                foreach (var z in Pool)
                    if (SqliteDecimal.Compare(x, y) <= 0 && SqliteDecimal.Compare(y, z) <= 0)
                        Assert.True(SqliteDecimal.Compare(x, z) <= 0, $"{x} <= {y} <= {z} require {x} <= {z}");
    }

    [Fact(DisplayName = "ORML-522 L-7 numeric-looking text is ordered by value, and only text that is no number is ordinal")]
    public void Only_a_text_that_is_no_number_is_ordinal()
    {
        Assert.True(SqliteDecimal.Compare("12", "5") > 0);
        Assert.True(SqliteDecimal.Compare("1e20000", "5") > 0);
        Assert.True(SqliteDecimal.Compare("1e10001", "1e9999") > 0);
        Assert.True(string.CompareOrdinal("12", "5") < 0);
        Assert.True(SqliteDecimal.Compare("abc", "abd") < 0);
        Assert.True(SqliteDecimal.Compare("1e", "1") > 0);
    }

    [Fact(DisplayName = "ORML-522 R3-01 the largest whole number the reader admits is compared in bounded time")]
    public void The_largest_number_is_compared_in_bounded_time()
    {
        var text = SqliteJsonInput.NumericText(new string('9', 131_072));
        Assert.NotNull(text);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        Assert.True(SqliteDecimal.Compare(text!, "1") > 0);
        Assert.True(SqliteDecimal.Compare(text!, text!) == 0);
        Assert.True(SqliteDecimal.Compare(text!, "1e131072") < 0);
        watch.Stop();
        Assert.True(watch.ElapsedMilliseconds < 500, $"three comparisons took {watch.ElapsedMilliseconds} ms");
    }

    public static TheoryData<string, bool> Reads() => new()
    {
        // The exponent: a number of 131072 digits and no more, a scale of 16383 and no more, a zero held to the scale only.
        { "1e131071", true },
        { "1e131072", false },
        { "9e131071", true },
        { "12345e131067", true },
        { "12345e131068", false },
        { "0.5e131072", true },
        { "0.5e131073", false },
        { "0.0001e131075", true },
        { "0.0001e131076", false },
        { "1e-16383", true },
        { "1e-16384", false },
        { "1e-20000", false },
        { "1e-100000", false },
        { "-1e131071", true },
        { "-1e-16384", false },
        { "1000e-3", true },
        { "1" + "e20000", true },
        { "1.5e-16383", false },
        { "15e-16383", true },
        { "0e1073741822", true },
        { "0e1073741823", true },
        { "0e1073741824", false },
        { "0e99999999999", false },
        { "0.0e1073741823", true },
        { "0e-16383", true },
        { "0e-16384", false },
        { "0e-1073741822", false },
        { "1e1073741822", false },
        { "1e1073741823", false },
        // The digits before the point, leading zeros not counted.
        { "1" + "00000" + "e5", true },
        { "0001e5", true },
        // Written out in full.
        { "0.5", true },
        // A zero is a number whatever its spelling, a text that is not is not.
        { "0e0", true },
        { "e5", false },
    };

    [Theory(DisplayName = "ORML-522 R3-01 R3-02 the reader reads a text as a number where PostgreSQL does, at the exponent and digit limits")]
    [MemberData(nameof(Reads))]
    public void The_reader_holds_the_limits_of_numeric(string member, bool read) =>
        Assert.Equal(read, SqliteJsonInput.NumericText(member) is not null);

    public static TheoryData<string, bool> LongReads()
    {
        var data = new TheoryData<string, bool>
        {
            { Zeros(200_000) + "1", true },
            { "-" + Zeros(140_000) + "7", true },
            { Zeros(200_000) + "." + Zeros(16_383), true },
            { Zeros(200_000) + "." + Zeros(16_384), false },
            { "1" + Zeros(131_071), true },
            { "1" + Zeros(131_072), false },
            { new string('9', 131_072), true },
            { new string('9', 131_073), false },
            { "0." + Zeros(16_382) + "1", true },
            { "0." + Zeros(16_383) + "1", false },
            { "1." + Zeros(16_383), true },
            { "1." + Zeros(16_384), false },
            { "1." + Zeros(30_000), false },
            { "0." + Zeros(20_000) + "1", false },
            { "0." + Zeros(20_000) + "1e20000", true },
            { "0." + Zeros(20_000) + "1e20001", true },
            { "0." + Zeros(20_000) + "1e19999", true },
            { "1" + Zeros(20_000) + "e-20000", false },
            { "1" + Zeros(20_000) + "e-16383", true },
            { "1" + Zeros(20_000) + "e-16384", false },
            { "0." + Zeros(17_000) + "e17000", true },
            { "0." + Zeros(17_000) + "e16999", true },
            { "0." + Zeros(17_000), false },
            { "0." + Zeros(16_383), true },
        };
        return data;
    }

    [Theory(DisplayName = "ORML-522 R3-02 L-3 the reader counts digits as PostgreSQL does: leading zeros are free, the scale is held to 16383, whole digits to 131072")]
    [MemberData(nameof(LongReads))]
    public void The_reader_counts_digits_as_numeric_does(string member, bool read) =>
        Assert.Equal(read, SqliteJsonInput.NumericText(member) is not null);

    // The two edges of 131072 digits, in the one spelling whose read is not slow (the read of a 0x, 0o or 0b spelling multiplies once per
    // digit, ORML-523 owes it linear): 10^131072 - 1 is a number, 10^131072 is not. The other radixes are held to the same
    // cap by the digits they count before the number is built, and those texts cost one pass.
    public static TheoryData<string, bool> Spellings()
    {
        var below = (TenPow131072 - 1).ToString("x", CultureInfo.InvariantCulture).TrimStart('0');
        var at = TenPow131072.ToString("x", CultureInfo.InvariantCulture).TrimStart('0');
        return new TheoryData<string, bool>
        {
            { "0x" + below, true },
            { "-0x" + below, true },
            { "0X" + Zeros(5_000) + below, true },
            { "0x" + at, false },
            { "0x" + new string('f', 110_000), false },
            { "0o" + new string('7', 150_000), false },
            { "0b" + new string('1', 435_413), false },
            { "0b1" + Zeros(435_412), false },
            { "0x" + Zeros(300_000) + "1f", true },
            { "0x0", true },
            { "0x1_f", true },
            { "0b1_0", true },
            { "0o7_7", true },
        };
    }

    [Theory(DisplayName = "ORML-522 R3-02 L-3 the 0x, 0o and 0b spellings are held to the 131072 digits of numeric like every other spelling")]
    [MemberData(nameof(Spellings))]
    public void The_reader_holds_every_spelling_to_the_digits_of_numeric(string member, bool read) =>
        Assert.Equal(read, SqliteJsonInput.NumericText(member) is not null);

    [Fact(DisplayName = "ORML-522 R3-01 the double read and the exact text agree on which members are numbers at the limits")]
    public void The_double_read_and_the_exact_text_agree()
    {
        string[] members =
        [
            "1e131071", "1e131072", "1e-16383", "1e-16384", "0e1073741823", "0e1073741824", "0." + Zeros(16_383), "0." + Zeros(16_384),
            Zeros(200_000) + "1", "1" + Zeros(131_071), "1" + Zeros(131_072), "0x" + new string('f', 110_000), "0b1" + Zeros(435_413),
        ];
        foreach (var member in members)
            Assert.Equal(SqliteJsonInput.NumericText(member) is null, SqliteJsonInput.Numeric(member) is null);
    }

    [Fact(DisplayName = "ORML-522 R3-01 every text the reader hands over is ordered by value against a literal, whatever it was written with")]
    public void What_the_reader_hands_over_is_ordered_by_value()
    {
        string[] members = ["1e20000", "1e131071", "-1e20000", "0.5e10001", "1e-16383", "-1e-16383", "0e1073741822", Zeros(200_000) + "5", "0." + Zeros(16_382) + "1"];
        string[] literals = ["0", "5", "-5", "0.5", "7.25", "79228162514264337593543950335"];
        foreach (var member in members)
        {
            var text = SqliteJsonInput.NumericText(member);
            Assert.NotNull(text);
            foreach (var literal in literals)
                Assert.True(
                    Math.Sign(Oracle(Normal(member), literal)) == Math.Sign(SqliteDecimal.Compare(text!, literal)),
                    $"member {member.Length switch { > 40 => member[..12] + "(" + member.Length + ")", _ => member }} read as a text of length {text!.Length} against {literal}");
        }
    }

    private static string Normal(string member) => member.TrimStart('0') is { Length: > 0 } t ? (t[0] is '.' or 'e' ? "0" + t : t) : "0";
}
