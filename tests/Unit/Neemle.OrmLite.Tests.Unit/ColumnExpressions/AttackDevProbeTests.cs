// Provenance (section 803.8): ORML-280, FULL, round 1. Attempt D1 written by the lane that runs the pass, placed unchanged except for the
// class shell and three member rows: 1e-20000, 1e-100000 and -1e-20000 are numbers PostgreSQL refuses (a scale above 16383), which the reader now
// reads as missing (ORML-522, see SqliteDecimalExtremesTests), so the rows are moved to the scale limit, 16383. D2 to D6 are held for ORML-523 and ORML-524 and stay on the held branch.
using System.Globalization;
using System.Numerics;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.ColumnExpressions;

public sealed class AttackDevProbeTests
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
    [InlineData("1e-16383", "0.5")]
    [InlineData("1e-16000", "0.5")]
    [InlineData("-1e20000", "5")]
    [InlineData("-1e-16383", "-0.5")]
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
}
