using System.Globalization;
using Microsoft.Data.Sqlite;
using Neemle.OrmLite.Nodes;
using SQLitePCL;
using static Neemle.OrmLite.Sqlite.SqliteEngineValues;

namespace Neemle.OrmLite.Sqlite;

internal static class SqliteDecimal
{
    internal const string Collation = "orm_decimal";

    internal const string FitsFunction = "orm_decimal_fits";

    internal const string SumFunction = "orm_decimal_sum";

    internal const string AverageFunction = "orm_decimal_average";

    internal const string ZeroText = "0";

    internal const string CollateKeyword = "COLLATE";

    internal const int MaxPrecision = 28;

    private const NumberStyles Style = NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint;

    internal static bool Accepts(TypeRef type) =>
        type.Precision <= MaxPrecision && type.Scale >= 0 && (type.Precision == 0 ? type.Scale == 0 : type.Scale <= type.Precision);

    internal static NotSupportedException Refusal(TypeRef type) =>
        new NotSupportedException($"a decimal column of precision {type.Precision} and scale {type.Scale} is not one provider 'sqlite' stores exactly: the precision is at most {MaxPrecision} digits and the scale is 0 to the precision.");

    internal static NotSupportedException CastRefusal() =>
        new NotSupportedException("SQLite has no exact decimal cast: CAST AS real would round through a double, so provider 'sqlite' refuses it. Compare and store the decimal as it is.");

    internal static void Register(SqliteConnection connection, sqlite3 handle)
    {
        connection.CreateCollation(Collation, Compare);
        SqliteEngineFunctions.Scalar(handle, FitsFunction, 3, a => Fits(TextOf(a[0]), LongOf(a[1]), LongOf(a[2])));
        new SqliteEngineAggregate<decimal?>(null, (total, a) => Add(total, TextOf(a[0])), total => Text(total))
            .Register(handle, SumFunction, 1);
        new SqliteEngineAggregate<(decimal Sum, long Count, long Scale)>(
                (0m, 0L, 0L), (state, a) => Accumulate(state, TextOf(a[0]), LongOf(a[1])), state => Average(state))
            .Register(handle, AverageFunction, 2);
    }

    private static (decimal Sum, long Count, long Scale) Accumulate((decimal Sum, long Count, long Scale) state, string? value, long scale) =>
        value is null
            ? (state.Sum, state.Count, scale)
            : (state.Sum + decimal.Parse(value, Style, CultureInfo.InvariantCulture), state.Count + 1, scale);

    private static string? Average((decimal Sum, long Count, long Scale) state) =>
        state.Count == 0
            ? null
            : Math.Round(state.Sum / state.Count, (int)state.Scale, MidpointRounding.AwayFromZero).ToString(CultureInfo.InvariantCulture);

    // The order of two texts as the numbers they spell. A decimal holds 28 digits, so a number that is longer than that, or that is
    // written with an exponent (a JSON number read as text), is ordered by its sign, then by where its first significant digit
    // stands (the exponent, as a number: nothing is expanded, whatever its size), then by its digits; a text that is no number
    // at all falls back to the ordinal order of the texts.
    internal static int Compare(string left, string right)
    {
        if (left.Length <= MaxPrecision && right.Length <= MaxPrecision
            && decimal.TryParse(left, Style, CultureInfo.InvariantCulture, out var a)
            && decimal.TryParse(right, Style, CultureInfo.InvariantCulture, out var b))
            return a.CompareTo(b);
        return Spell(left) is { } x && Spell(right) is { } y ? Order(x, y) : string.CompareOrdinal(left, right);
    }

    // An exponent beyond 10^17 is ordered as 10^17: no text the reader hands over has one (PostgreSQL reads none), and
    // the order stays a total one.
    private const long ExponentBound = 100_000_000_000_000_000;

    // The number a text spells: its sign, the digits that matter (no leading and no trailing zero) and Magnitude, the number of
    // digits before the point once the number is written as 0.DIGITS * 10^Magnitude. Zero has no digits and no sign.
    private readonly record struct Spelling(bool Negative, long Magnitude, string Digits)
    {
        internal bool IsZero => Digits.Length == 0;
    }

    // sign, digits and a point, then an optional exponent.
    private static Spelling? Spell(string text)
    {
        var i = 0;
        var negative = text.Length > 0 && text[0] == '-';
        if (text.Length > 0 && (text[0] == '-' || text[0] == '+')) i++;
        var digits = new char[text.Length];
        var count = 0;
        var whole = 0;
        var seenPoint = false;
        for (; i < text.Length && (char.IsAsciiDigit(text[i]) || (text[i] == '.' && !seenPoint)); i++)
        {
            if (text[i] == '.') seenPoint = true;
            else
            {
                digits[count++] = text[i];
                if (!seenPoint) whole++;
            }
        }
        if (count == 0) return null;
        var exponent = 0L;
        if (i < text.Length && (text[i] == 'e' || text[i] == 'E') && Exponent(text.AsSpan(i + 1)) is { } read)
        {
            exponent = read;
            i = text.Length;
        }
        if (i != text.Length) return null;
        var start = 0;
        while (start < count && digits[start] == '0') start++;
        var end = count;
        while (end > start && digits[end - 1] == '0') end--;
        if (start == end) return new Spelling(false, 0, string.Empty);
        return new Spelling(negative, whole - start + exponent, new string(digits, start, end - start));
    }

    private static long? Exponent(ReadOnlySpan<char> text)
    {
        var i = 0;
        var negative = text.Length > 0 && text[0] == '-';
        if (text.Length > 0 && (text[0] == '-' || text[0] == '+')) i++;
        if (i == text.Length) return null;
        var value = 0L;
        for (; i < text.Length; i++)
        {
            if (!char.IsAsciiDigit(text[i])) return null;
            if (value < ExponentBound) value = value * 10 + (text[i] - '0');
        }
        value = Math.Min(value, ExponentBound);
        return negative ? -value : value;
    }

    private static int Order(Spelling a, Spelling b)
    {
        var sign = (a.IsZero ? 0 : a.Negative ? -1 : 1).CompareTo(b.IsZero ? 0 : b.Negative ? -1 : 1);
        if (sign != 0 || a.IsZero) return sign;
        var magnitude = a.Magnitude.CompareTo(b.Magnitude);
        if (magnitude == 0) magnitude = Math.Sign(string.CompareOrdinal(a.Digits, b.Digits));
        return a.Negative ? -magnitude : magnitude;
    }

    internal static long? Fits(string? text, long precision, long scale)
    {
        if (text is null) return null;
        if (!decimal.TryParse(text, Style, CultureInfo.InvariantCulture, out _)) return 0;
        if (precision <= 0) return 1;
        var digits = text.TrimStart('+', '-');
        var point = digits.IndexOf('.', StringComparison.Ordinal);
        var whole = (point < 0 ? digits : digits[..point]).TrimStart('0');
        var fraction = point < 0 ? "" : digits[(point + 1)..].TrimEnd('0');
        return whole.Length <= precision - scale && fraction.Length <= scale ? 1 : 0;
    }

    private static decimal? Add(decimal? total, string? value) =>
        value is null ? total : (total ?? 0m) + decimal.Parse(value, Style, CultureInfo.InvariantCulture);

    private static string? Text(decimal? total) => total?.ToString(CultureInfo.InvariantCulture);
}
