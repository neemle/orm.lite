using System.Globalization;
using System.Numerics;

namespace Neemle.OrmLite.Sqlite;

// The exact sum and the exact average of decimal texts (ORML-527). The registered aggregates orm_decimal_sum and
// orm_decimal_average (SqliteDecimal.Register) fold every value of a group into one immutable Sum: the engine hands the
// one seed to every group, so a state that changed in place would leak from one group into the next. A Sum is the
// unscaled integer of the total plus one scale, the largest scale of any value seen (1.10 + 2.20 is 3.30, as a numeric
// sum of PostgreSQL is). It has two lanes. The narrow lane holds an Int128 while the total is at most 2^96 - 1, the
// range of a System.Decimal, so a row costs no allocation. The wide lane holds a BigInteger, entered when the total
// passes that bound or when lining two scales up would not fit an Int128, and never left; it has no range limit. A
// value is read as System.Decimal reads it (so a text that is no decimal is refused as it always was); only a sum has
// no bound, never an input.
internal static class SqliteDecimalTotal
{
    internal const int MaxScale = 28;

    // The largest unscaled total of the narrow lane: the 96 bits of a System.Decimal.
    private static readonly Int128 NarrowMax = (Int128.One << 96) - 1;

    // Lining a scale up multiplies by 10^delta; a narrow operand is multiplied only while the product stays below
    // 2^125, so the sum of two of them cannot overflow an Int128.
    private static readonly Int128 AlignLimit = Int128.One << 125;

    private static readonly Int128[] Powers = BuildPowers();

    private static readonly Int128[] Bounds = [.. Powers.Select(power => AlignLimit / power)];

    private static readonly BigInteger[] BigPowers = [.. Powers.Select(power => (BigInteger)power)];

    internal readonly struct Sum
    {
        private readonly Int128 _narrow;
        private readonly BigInteger _wide;

        private Sum(Int128 narrow, BigInteger wide, bool isWide, int scale, long count)
        {
            _narrow = narrow;
            _wide = wide;
            IsWide = isWide;
            Scale = scale;
            Count = count;
        }

        // The number of values that were not null; no value at all is a null total.
        internal long Count { get; }

        internal int Scale { get; }

        internal bool IsWide { get; }

        internal Int128 Narrow => _narrow;

        internal BigInteger Unscaled => IsWide ? _wide : _narrow;

        internal static Sum OfNarrow(Int128 value, int scale, long count) => new(value, default, false, scale, count);

        internal static Sum OfWide(BigInteger value, int scale, long count) => new(default, value, true, scale, count);
    }

    // The total with one more value; a null value is no row and leaves it as it is.
    internal static Sum Add(Sum total, string? value)
    {
        if (value is null) return total;
        var (unscaled, scale) = Read(value);
        if (total.Count == 0) return Sum.OfNarrow(unscaled, scale, 1);
        var common = Math.Max(total.Scale, scale);
        if (!total.IsWide && TryNarrow(total, unscaled, scale, common, out var narrow)) return narrow;
        return Widen(total, unscaled, scale, common);
    }

    internal static string? Text(Sum total) => total.Count == 0 ? null : Format(total.Unscaled, total.Scale);

    // The mean of the values, rounded once to `scale` places, half away from zero: (2 |N| 10^t + D) / (2 D) with D the
    // count times 10^s. The text keeps the scale the sum has when the stated scale is wider (31.0 over 2 at 4 places is
    // 15.5) and the stated scale when it is narrower or equal (2.500 at 2 places is 2.50). No value at all is null, and
    // then the scale is not looked at.
    internal static string? Average(Sum total, long scale)
    {
        if (total.Count == 0) return null;
        if (scale is < 0 or > MaxScale)
            throw new ArgumentOutOfRangeException(
                "decimals", "Decimal can only round to between 0 and 28 digits of precision.");
        var places = (int)scale;
        var divisor = total.Count * BigPowers[total.Scale];
        var magnitude = ((2 * BigInteger.Abs(total.Unscaled) * BigPowers[places]) + divisor) / (2 * divisor);
        var shown = places;
        var floor = Math.Min(places, total.Scale);
        while (shown > floor && magnitude % 10 == 0)
        {
            magnitude /= 10;
            shown--;
        }
        return Format(total.Unscaled.Sign < 0 ? -magnitude : magnitude, shown);
    }

    private static Int128[] BuildPowers()
    {
        var powers = new Int128[MaxScale + 1];
        powers[0] = Int128.One;
        for (var i = 1; i <= MaxScale; i++) powers[i] = powers[i - 1] * 10;
        return powers;
    }

    // The unscaled integer (signed) and the scale of a text, as System.Decimal holds it: three 32-bit words, the scale
    // and the sign in the fourth.
    private static (Int128 Unscaled, int Scale) Read(string value)
    {
        Span<int> bits = stackalloc int[4];
        decimal.GetBits(decimal.Parse(value, SqliteDecimal.Style, CultureInfo.InvariantCulture), bits);
        var magnitude = ((Int128)(uint)bits[2] << 64) | ((Int128)(uint)bits[1] << 32) | (uint)bits[0];
        return (bits[3] < 0 ? -magnitude : magnitude, (bits[3] >> 16) & 0xFF);
    }

    // The sum in the narrow lane, or false when a scale cannot be lined up without leaving the Int128. The sum itself
    // may pass 2^96 - 1: then it is the first wide total.
    private static bool TryNarrow(Sum total, Int128 unscaled, int scale, int common, out Sum result)
    {
        result = default;
        if (!Aligns(total.Narrow, common - total.Scale, out var left)
            || !Aligns(unscaled, common - scale, out var right))
            return false;
        var sum = left + right;
        var count = total.Count + 1;
        result = Int128.Abs(sum) <= NarrowMax ? Sum.OfNarrow(sum, common, count) : Sum.OfWide(sum, common, count);
        return true;
    }

    private static bool Aligns(Int128 value, int delta, out Int128 aligned)
    {
        aligned = default;
        if (Int128.Abs(value) > Bounds[delta]) return false;
        aligned = value * Powers[delta];
        return true;
    }

    private static Sum Widen(Sum total, Int128 unscaled, int scale, int common)
    {
        var left = total.Unscaled * BigPowers[common - total.Scale];
        var right = (BigInteger)unscaled * BigPowers[common - scale];
        return Sum.OfWide(left + right, common, total.Count + 1);
    }

    // sign (none for zero), the digits and the point placed `scale` digits from the end; no exponent. The digits are
    // written with the invariant culture: the current one may write its own negative sign.
    private static string Format(BigInteger unscaled, int scale)
    {
        var digits = BigInteger.Abs(unscaled).ToString(CultureInfo.InvariantCulture).PadLeft(scale + 1, '0');
        var whole = digits.Length - scale;
        var text = scale == 0 ? digits : string.Concat(digits.AsSpan(0, whole), ".", digits.AsSpan(whole));
        return unscaled.Sign < 0 ? "-" + text : text;
    }
}
