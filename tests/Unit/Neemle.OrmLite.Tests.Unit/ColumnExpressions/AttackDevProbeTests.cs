// Provenance (section 803.8): ORML-280, FULL, round 1. Attempts written by the lane that runs the pass (not reviewer-authored).
using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using Neemle.OrmLite.Sqlite;
using Xunit.Abstractions;

namespace Neemle.OrmLite.Tests.Unit.ColumnExpressions;

public sealed class AttackDevProbeTests(ITestOutputHelper output)
{
    // The number a text spells, as mantissa and power of ten, by an independent reading (no code of the library).
    private static (BigInteger Mantissa, BigInteger Exponent) Spell(string text)
    {
        var s = text.Trim();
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
        var digits = s.Replace(".", "", StringComparison.Ordinal);
        var mantissa = BigInteger.Parse(digits, CultureInfo.InvariantCulture);
        return (negative ? -mantissa : mantissa, exponent - fraction);
    }

    private static int Oracle(string a, string b)
    {
        var (ma, ea) = Spell(a);
        var (mb, eb) = Spell(b);
        var low = BigInteger.Min(ea, eb);
        var scaleA = BigInteger.Pow(10, (int)(ea - low));
        var scaleB = BigInteger.Pow(10, (int)(eb - low));
        return (ma * scaleA).CompareTo(mb * scaleB);
    }

    // A string member the reader reads as a number (PostgreSQL does too): the text it hands the collation, against a decimal
    // literal as the serializer writes it, must order by value whatever the exponent the member was written with.
    [Theory(DisplayName = "ATTACK D1 a member read as a number is ordered by value against a decimal literal at every exponent the reader accepts")]
    [InlineData("1e20000", "5")]
    [InlineData("1e100000", "5")]
    [InlineData("1e131071", "5")]
    [InlineData("1e-20000", "0.5")]
    [InlineData("1e-100000", "0.5")]
    [InlineData("-1e20000", "5")]
    [InlineData("-1e-20000", "-0.5")]
    [InlineData("0.5e10001", "5")]
    [InlineData("1e10000", "5")]
    [InlineData("1e-10000", "0.5")]
    public void The_text_the_reader_hands_over_orders_by_value(string member, string literal)
    {
        var text = SqliteJsonInput.NumericText(member);
        Assert.NotNull(text);
        var expected = Math.Sign(Oracle(text!, literal));
        var actual = Math.Sign(SqliteDecimal.Compare(text!, literal));
        Assert.True(expected == actual, $"member {member} read as '{text}' against {literal}: oracle {expected}, collation {actual}");
    }

    // Speed: a decimal of the largest precision a column holds (28 digits and a point) is a legitimate value and is compared on
    // every row of a scan; it must not allocate per comparison.
    [Fact(DisplayName = "ATTACK D2 a stored decimal of 28 digits compares without allocation", Skip = "HELD (section 803.8): ORML-524 owes an allocation-free decimal collation for a 28-digit stored decimal (ORML-280 FULL round 1, finding R3-06, attempt D2)")]
    public void A_28_digit_stored_decimal_compares_without_allocation()
    {
        const string left = "1234567890123456789012345.678";
        const string right = "9.5";
        for (var i = 0; i < 1000; i++) SqliteDecimal.Compare(left, right);
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < 10_000; i++) SqliteDecimal.Compare(left, right);
        var bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        output.WriteLine($"allocated {bytes} bytes over 10000 compares of a 28-digit decimal");
        Assert.True(bytes == 0, $"a 28-digit stored decimal allocated {bytes} bytes over 10000 compares");
    }

    // Security (DoS): the cost of one comparison grows with the digits a hostile text carries.
    [Theory(DisplayName = "ATTACK D3 the cost of one comparison of a long fraction")]
    [InlineData(10_000)]
    [InlineData(20_000)]
    [InlineData(40_000)]
    [InlineData(80_000)]
    public void Cost_of_a_long_fraction(int digits)
    {
        var text = SqliteJsonInput.NumericText("0." + new string('0', digits) + "1");
        Assert.NotNull(text);
        var watch = Stopwatch.StartNew();
        var sign = SqliteDecimal.Compare(text!, "0");
        watch.Stop();
        output.WriteLine($"fraction digits {digits}: compare {watch.ElapsedMilliseconds} ms");
        Assert.True(sign > 0);
        Assert.True(watch.ElapsedMilliseconds < 250, $"{digits} fraction digits: one compare took {watch.ElapsedMilliseconds} ms");
    }

    [Theory(DisplayName = "ATTACK D4 the cost of reading a hexadecimal member of many digits", Skip = "HELD (section 803.8): ORML-523 owes the 0x/0o/0b string member read to be linear in its digits (ORML-280 FULL round 1, finding R3-03, attempt D4)")]
    [InlineData(10_000)]
    [InlineData(20_000)]
    [InlineData(40_000)]
    [InlineData(80_000)]
    public void Cost_of_a_long_hexadecimal(int digits)
    {
        var watch = Stopwatch.StartNew();
        var text = SqliteJsonInput.NumericText("0x" + new string('f', digits));
        watch.Stop();
        output.WriteLine($"hex digits {digits}: read {watch.ElapsedMilliseconds} ms");
        Assert.NotNull(text);
        Assert.True(watch.ElapsedMilliseconds < 250, $"{digits} hex digits: one read took {watch.ElapsedMilliseconds} ms");
    }

    // The same cost through the 131072-digit whole-number cap: the largest member the reader admits, compared with a literal.
    [Fact(DisplayName = "ATTACK D5 the largest whole number the reader admits compares in bounded time")]
    public void Cost_of_the_largest_whole_number()
    {
        var member = "9" + new string('9', 131_071);
        var read = Stopwatch.StartNew();
        var text = SqliteJsonInput.NumericText(member);
        read.Stop();
        Assert.NotNull(text);
        var compare = Stopwatch.StartNew();
        var sign = SqliteDecimal.Compare(text!, "1");
        compare.Stop();
        output.WriteLine($"131072 whole digits: read {read.ElapsedMilliseconds} ms, compare {compare.ElapsedMilliseconds} ms");
        Assert.True(sign > 0);
        Assert.True(read.ElapsedMilliseconds + compare.ElapsedMilliseconds < 250, $"read {read.ElapsedMilliseconds} ms, compare {compare.ElapsedMilliseconds} ms");
    }

    // Which part of the hexadecimal cost is new: the double read that existed before this chain, or the exact text it adds.
    [Fact(DisplayName = "ATTACK D6 the exact text of a hexadecimal member costs no more than twice its double read")]
    public void The_exact_text_adds_little_to_the_double_read()
    {
        var member = "0x" + new string('f', 80_000);
        SqliteJsonInput.Numeric("0x" + new string('f', 2_000));
        var old = Stopwatch.StartNew();
        var value = SqliteJsonInput.Numeric(member);
        old.Stop();
        var added = Stopwatch.StartNew();
        var text = SqliteJsonInput.NumericText(member);
        added.Stop();
        var compare = Stopwatch.StartNew();
        var sign = SqliteDecimal.Compare(text!, "5");
        compare.Stop();
        output.WriteLine($"80000 hex digits: double read {old.ElapsedMilliseconds} ms, exact text {added.ElapsedMilliseconds} ms (text length {text!.Length}), collation {compare.ElapsedMilliseconds} ms");
        Assert.NotNull(value);
        Assert.True(sign > 0);
        Assert.True(added.ElapsedMilliseconds <= 2 * old.ElapsedMilliseconds + 20, $"double read {old.ElapsedMilliseconds} ms, exact text {added.ElapsedMilliseconds} ms");
    }
}
