using System.Globalization;
using System.Numerics;
using System.Text;

namespace Neemle.OrmLite.Tests;

// ORML-527: the oracle of the exact decimal sum and average, written from the INPUT TEXTS by another route than the
// code it judges (section 0.17): the point is stripped from the text, the digits are a BigInteger, the scale is tracked
// as the number of fraction characters, and the answer is built by inserting a point into a string. It never touches
// the SqliteDecimalTotal state, System.Decimal arithmetic or a power table. Engine-free: the Unit and the Integration
// tier share it.
internal static class DecimalOracle
{
    // The sum as the text of a numeric sum: the largest scale written, no sign for zero; null when no value is not
    // null.
    internal static string? Sum(IEnumerable<string?> values)
    {
        var present = values.Where(v => v is not null).Select(v => v!).ToList();
        if (present.Count == 0) return null;
        var scale = present.Max(FractionLength);
        var total = present.Aggregate(BigInteger.Zero, (acc, text) => acc + Scaled(text, scale));
        return Written(total, scale);
    }

    // The mean rounded half away from zero to `places`, as the text rule of the aggregate states it: the scale written
    // is `places` when that is not above the scale of the sum, and otherwise `places` less the trailing zeros that
    // are not needed to keep the scale of the sum.
    internal static string? Average(IEnumerable<string?> values, int places)
    {
        var present = values.Where(v => v is not null).Select(v => v!).ToList();
        if (present.Count == 0) return null;
        var scale = present.Max(FractionLength);
        var total = present.Aggregate(BigInteger.Zero, (acc, text) => acc + Scaled(text, scale));
        var numerator = BigInteger.Abs(total) * TenPow(places);
        var denominator = present.Count * TenPow(scale);
        var quotient = BigInteger.DivRem(numerator, denominator, out var remainder);
        if (remainder * 2 >= denominator) quotient += 1;
        var text = Written(total.Sign < 0 ? -quotient : quotient, places);
        var minimum = Math.Min(places, scale);
        while (FractionLength(text) > minimum && text.EndsWith('0')) text = text[..^1];
        return text.EndsWith('.') ? text[..^1] : text;
    }

    internal static int FractionLength(string text)
    {
        var point = text.IndexOf('.', StringComparison.Ordinal);
        return point < 0 ? 0 : text.Length - point - 1;
    }

    // 1 followed by `zeros` zeros, parsed from that text: no power function is shared with the code under test.
    private static BigInteger TenPow(int zeros) =>
        BigInteger.Parse("1" + new string('0', zeros), CultureInfo.InvariantCulture);

    private static BigInteger Scaled(string text, int scale)
    {
        var zeros = new string('0', scale - FractionLength(text));
        var padded = text.Replace(".", string.Empty, StringComparison.Ordinal) + zeros;
        return BigInteger.Parse(padded, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
    }

    // The digits of the magnitude with a point `scale` characters from the end, a minus for a negative number only.
    private static string Written(BigInteger value, int scale)
    {
        var digits = BigInteger.Abs(value).ToString(CultureInfo.InvariantCulture);
        if (digits.Length <= scale) digits = new string('0', scale - digits.Length + 1) + digits;
        var text = new StringBuilder(digits);
        if (scale > 0) text.Insert(digits.Length - scale, '.');
        return (value.Sign < 0 ? "-" : string.Empty) + text;
    }
}
