using System.Globalization;
using System.Numerics;

namespace Neemle.OrmLite.Sqlite;

internal static class SqliteDecimalTotal
{
    internal const int MaxScale = 28;

    private static readonly Int128 NarrowMax = (Int128.One << 96) - 1;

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

        internal long Count { get; }

        internal int Scale { get; }

        internal bool IsWide { get; }

        internal Int128 Narrow => _narrow;

        internal BigInteger Unscaled => IsWide ? _wide : _narrow;

        internal static Sum OfNarrow(Int128 value, int scale, long count) => new(value, default, false, scale, count);

        internal static Sum OfWide(BigInteger value, int scale, long count) => new(default, value, true, scale, count);
    }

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

    private static (Int128 Unscaled, int Scale) Read(string value)
    {
        Span<int> bits = stackalloc int[4];
        decimal.GetBits(decimal.Parse(value, SqliteDecimal.Style, CultureInfo.InvariantCulture), bits);
        var magnitude = ((Int128)(uint)bits[2] << 64) | ((Int128)(uint)bits[1] << 32) | (uint)bits[0];
        return (bits[3] < 0 ? -magnitude : magnitude, (bits[3] >> 16) & 0xFF);
    }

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

    private static string Format(BigInteger unscaled, int scale)
    {
        var digits = BigInteger.Abs(unscaled).ToString(CultureInfo.InvariantCulture).PadLeft(scale + 1, '0');
        var whole = digits.Length - scale;
        var text = scale == 0 ? digits : string.Concat(digits.AsSpan(0, whole), ".", digits.AsSpan(whole));
        return unscaled.Sign < 0 ? "-" + text : text;
    }
}
