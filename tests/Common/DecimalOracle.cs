using System.Globalization;
using System.Numerics;
using System.Text;

namespace Neemle.OrmLite.Tests;

internal static class DecimalOracle
{
    internal static string? Sum(IEnumerable<string?> values)
    {
        var present = values.Where(v => v is not null).Select(v => v!).ToList();
        if (present.Count == 0) return null;
        var scale = present.Max(FractionLength);
        var total = present.Aggregate(BigInteger.Zero, (acc, text) => acc + Scaled(text, scale));
        return Written(total, scale);
    }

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

    private static BigInteger TenPow(int zeros) =>
        BigInteger.Parse("1" + new string('0', zeros), CultureInfo.InvariantCulture);

    private static BigInteger Scaled(string text, int scale)
    {
        var zeros = new string('0', scale - FractionLength(text));
        var padded = text.Replace(".", string.Empty, StringComparison.Ordinal) + zeros;
        return BigInteger.Parse(padded, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
    }

    private static string Written(BigInteger value, int scale)
    {
        var digits = BigInteger.Abs(value).ToString(CultureInfo.InvariantCulture);
        if (digits.Length <= scale) digits = new string('0', scale - digits.Length + 1) + digits;
        var text = new StringBuilder(digits);
        if (scale > 0) text.Insert(digits.Length - scale, '.');
        return (value.Sign < 0 ? "-" : string.Empty) + text;
    }
}
