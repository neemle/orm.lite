using System.Globalization;
using System.Numerics;

namespace Neemle.OrmLite.Sqlite;

internal static class SqliteJsonInput
{
    // The limits of the PostgreSQL numeric type, which the reader holds every spelling to so that a text it reads as a number is a
    // text PostgreSQL reads as the same number: at most 131072 digits before the point, at most 16383 after it (counting the zeros
    // an exponent does not take away), and an exponent no larger than int.MaxValue / 2. A zero is held to the last two only.
    internal const long MaxExponent = int.MaxValue / 2;

    private const int MaxWholeDigits = 131072;

    private const int MaxScale = 16383;

    // 10^131072 has 435412 bits: a whole number of fewer bits is below it, of more bits is above it.
    private const long WholeDigitsBits = 435412;

    // An int has at most 10 decimal, 8 hexadecimal, 11 octal or 32 binary digits once the leading zeros are gone; a text of more
    // significant digits than the longest of them is out of range, and is refused without a number built from it.
    private const int MaxIntegerDigits = 32;

    // The refusal messages carry the stored text up to this many characters, so that a long text does not travel into the
    // error text of the engine call.
    private const int MaxEchoedText = 64;

    internal static int Int32(string text)
    {
        var value = ParseInteger(text, out var tooLong);
        if (value is null && !tooLong)
            throw new FormatException($"invalid input syntax for type integer: \"{Echo(text)}\"");
        if (tooLong || value < int.MinValue || value > int.MaxValue)
            throw new OverflowException($"value \"{Echo(text)}\" is out of range for type integer");
        return (int)value!.Value;
    }

    private static string Echo(string text)
    {
        if (text.Length <= MaxEchoedText) return text;
        var length = char.IsHighSurrogate(text[MaxEchoedText - 1]) ? MaxEchoedText - 1 : MaxEchoedText;
        return text[..length] + "...";
    }

    internal static double? Numeric(string text)
    {
        var trimmed = Trim(text);
        if (trimmed.Length == 0) return null;
        if (Special(trimmed, signedNan: false) is { } special) return double.IsNaN(special) ? null : special;
        if (NonDecimal(trimmed) is { } integer) return (double)integer;
        return DecimalValue(trimmed, numeric: true);
    }

    internal static double? Float8(string text)
    {
        var trimmed = Trim(text);
        if (trimmed.Length == 0) return null;
        if (Special(trimmed, signedNan: true) is { } special) return double.IsNaN(special) ? null : special;
        if (HexOnly(trimmed) is { } integer) return (double)integer;
        return DecimalValue(trimmed, numeric: false);
    }

    internal static bool? Boolean(string text)
    {
        var value = Trim(text);
        if (value.Length == 0) return null;
        var lower = value.ToLowerInvariant();
        switch (lower[0])
        {
            case 't':
                return "true".StartsWith(lower, StringComparison.Ordinal) ? true : null;
            case 'f':
                return "false".StartsWith(lower, StringComparison.Ordinal) ? false : null;
            case 'y':
                return "yes".StartsWith(lower, StringComparison.Ordinal) ? true : null;
            case 'n':
                return "no".StartsWith(lower, StringComparison.Ordinal) ? false : null;
            case 'o':
                if (lower == "on") return true;
                return lower is "of" or "off" ? false : null;
            case '1':
                return lower.Length == 1 ? true : null;
            case '0':
                return lower.Length == 1 ? false : null;
            default:
                return null;
        }
    }

    private static bool IsSpace(char c) => c is ' ' or '\t' or '\n' or '\r' or '\v' or '\f';

    private static string Trim(string text)
    {
        var start = 0;
        var end = text.Length;
        while (start < end && IsSpace(text[start])) start++;
        while (end > start && IsSpace(text[end - 1])) end--;
        return text[start..end];
    }

    private static double? Special(string text, bool signedNan)
    {
        var sign = 1.0;
        var rest = text;
        if (rest.Length > 0 && rest[0] is '+' or '-')
        {
            sign = rest[0] == '-' ? -1.0 : 1.0;
            rest = rest[1..];
        }
        if (rest.Equals("nan", StringComparison.OrdinalIgnoreCase) && (signedNan || rest.Length == text.Length)) return double.NaN;
        if (rest.Equals("inf", StringComparison.OrdinalIgnoreCase) || rest.Equals("infinity", StringComparison.OrdinalIgnoreCase))
            return sign * double.PositiveInfinity;
        return null;
    }

    // The one scan of a leading sign: the text without it, and whether it was a minus.
    private static string SplitSign(string text, out bool negative)
    {
        negative = false;
        if (text.Length == 0 || text[0] is not ('+' or '-')) return text;
        negative = text[0] == '-';
        return text[1..];
    }

    // The radix a whole-number text spells, 16, 8 or 2 after 0x, 0o or 0b (start is then the first digit), else 10.
    private static int RadixOf(string rest, out int start)
    {
        start = 0;
        if (rest.Length < 2 || rest[0] != '0') return 10;
        var radix = rest[1] switch
        {
            'x' or 'X' => 16,
            'o' or 'O' => 8,
            'b' or 'B' => 2,
            _ => 10,
        };
        if (radix != 10) start = 2;
        return radix;
    }

    // tooLong is set where the text is a whole number of more significant digits than the limit, which is then not built.
    private static BigInteger? ParseInteger(string text, out bool tooLong)
    {
        tooLong = false;
        var trimmed = Trim(text);
        if (trimmed.Length == 0) return null;
        var rest = SplitSign(trimmed, out var negative);
        var radix = RadixOf(rest, out var start);
        var magnitude = Magnitude(rest, radix, start, MaxIntegerDigits, out tooLong);
        return magnitude is { } value ? (negative ? -value : value) : null;
    }

    // The 0x, 0o and 0b spellings of a whole number as PostgreSQL reads them into numeric: null where the text is none of them or
    // the number has more than 131072 digits.
    private static BigInteger? NonDecimal(string trimmed)
    {
        var rest = SplitSign(trimmed, out var negative);
        if (TooManyDigits(rest)) return null;
        var magnitude = NonDecimalMagnitude(rest);
        if (magnitude is not { } value || !FitsWholeDigits(value)) return null;
        return negative ? -value : value;
    }

    // Counted before the number is built, so that a text of more digits than the cap allows costs one pass and no multiplication.
    private static bool TooManyDigits(string rest)
    {
        if (rest.Length < 2 || rest[0] != '0') return false;
        var bitsPerDigit = rest[1] switch { 'x' or 'X' => 4, 'o' or 'O' => 3, 'b' or 'B' => 1, _ => 0 };
        if (bitsPerDigit == 0) return false;
        long significant = 0;
        for (var i = 2; i < rest.Length; i++)
            if (rest[i] != '_' && (significant > 0 || rest[i] != '0')) significant++;
        return (significant - 1) * bitsPerDigit >= WholeDigitsBits;
    }

    private static bool FitsWholeDigits(BigInteger value)
    {
        var bits = value.GetBitLength();
        if (bits < WholeDigitsBits) return true;
        return bits == WholeDigitsBits && value < BigInteger.Pow(10, MaxWholeDigits);
    }

    private static BigInteger? HexOnly(string trimmed)
    {
        var rest = SplitSign(trimmed, out var negative);
        if (rest.Length < 3 || rest[0] != '0' || rest[1] is not ('x' or 'X')) return null;
        for (var i = 2; i < rest.Length; i++)
            if (!char.IsAsciiHexDigit(rest[i])) return null;
        var magnitude = BigInteger.Parse("0" + rest[2..], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);
        return negative ? -magnitude : magnitude;
    }

    private static BigInteger? NonDecimalMagnitude(string rest)
    {
        var radix = RadixOf(rest, out var start);
        return radix == 10 ? null : Magnitude(rest, radix, start, int.MaxValue, out _);
    }

    // The number a run of digits of the radix spells from start (underscores between digits as PostgreSQL reads them): null where
    // there is none or a character is not a digit, and with tooLong set, null too, where the significant digits are more than the
    // limit. One pass checks the text and counts, a second builds, so the cost is linear in the digits: a radix of 2, 8 or 16
    // packs its digits into bytes, and only the decimal radix multiplies, which the limit holds to a few digits.
    private static BigInteger? Magnitude(string rest, int radix, int start, int significantLimit, out bool tooLong)
    {
        tooLong = false;
        if (radix == 10 && (rest.Length == 0 || !char.IsAsciiDigit(rest[0]))) return null;
        long digits = 0;
        long significant = 0;
        for (var i = start; i < rest.Length; i++)
        {
            var c = rest[i];
            if (c == '_')
            {
                if (i + 1 >= rest.Length || DigitOf(rest[i + 1], radix) < 0) return null;
                continue;
            }
            var digit = DigitOf(c, radix);
            if (digit < 0) return null;
            digits++;
            if (significant > 0 || digit != 0) significant++;
        }
        if (digits == 0) return null;
        if (significant > significantLimit)
        {
            tooLong = true;
            return null;
        }
        return radix == 10 ? DecimalValueOf(rest) : PackedValueOf(rest, radix, start, digits);
    }

    private static BigInteger DecimalValueOf(string rest)
    {
        var value = BigInteger.Zero;
        foreach (var c in rest)
            if (c != '_') value = value * 10 + (c - '0');
        return value;
    }

    private static BigInteger PackedValueOf(string rest, int radix, int start, long digits)
    {
        var bitsPerDigit = radix switch { 16 => 4, 8 => 3, _ => 1 };
        var bytes = new byte[(digits * bitsPerDigit / 8) + 2];
        long bit = 0;
        for (var i = rest.Length - 1; i >= start; i--)
        {
            if (rest[i] == '_') continue;
            var shifted = DigitOf(rest[i], radix) << (int)(bit & 7);
            bytes[bit >> 3] |= (byte)shifted;
            bytes[(bit >> 3) + 1] |= (byte)(shifted >> 8);
            bit += bitsPerDigit;
        }
        return new BigInteger(bytes, isUnsigned: true);
    }

    private static int DigitOf(char c, int radix)
    {
        var digit = c switch
        {
            >= '0' and <= '9' => c - '0',
            >= 'a' and <= 'f' => c - 'a' + 10,
            >= 'A' and <= 'F' => c - 'A' + 10,
            _ => -1,
        };
        return digit < radix ? digit : -1;
    }

    // What Numeric reads, as the exact text of the number instead of a double: the digits, the point and the exponent as written
    // (spaces, underscores and the 0x, 0o and 0b forms read as PostgreSQL reads them), or null where Numeric reads no number
    // or reads one that has no text (NaN, an infinity).
    internal static string? NumericText(string text)
    {
        var trimmed = Trim(text);
        if (trimmed.Length == 0 || Special(trimmed, signedNan: false) is not null) return null;
        if (NonDecimal(trimmed) is { } integer) return integer.ToString(CultureInfo.InvariantCulture);
        return CleanDecimal(trimmed, numeric: true)?.Text;
    }

    private static double? DecimalValue(string trimmed, bool numeric)
    {
        if (CleanDecimal(trimmed, numeric) is not { } clean) return null;
        if (!double.TryParse(clean.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)) return null;
        if (!numeric && clean.NonZero && (double.IsInfinity(value) || value == 0)) return null;
        return value;
    }

    private static (string Text, bool NonZero)? CleanDecimal(string trimmed, bool numeric)
    {
        var i = 0;
        var cleaned = new System.Text.StringBuilder();
        if (trimmed[i] is '+' or '-') cleaned.Append(trimmed[i++]);
        var digitsBefore = 0;
        var digitsAfter = 0;
        var leadingZeros = 0;
        var seenPoint = false;
        var nonZero = false;
        while (i < trimmed.Length)
        {
            var c = trimmed[i];
            if (char.IsAsciiDigit(c))
            {
                cleaned.Append(c);
                if (c != '0') nonZero = true;
                else if (!nonZero) leadingZeros++;
                if (seenPoint) digitsAfter++;
                else digitsBefore++;
                i++;
            }
            else if (c == '.')
            {
                if (seenPoint) return null;
                seenPoint = true;
                cleaned.Append(c);
                i++;
            }
            else if (c == '_' && numeric)
            {
                if (i == 0 || !char.IsAsciiDigit(trimmed[i - 1]) || i + 1 >= trimmed.Length || !char.IsAsciiDigit(trimmed[i + 1])) return null;
                i++;
            }
            else
            {
                break;
            }
        }
        if (digitsBefore + digitsAfter == 0) return null;
        long exponent = 0;
        if (i < trimmed.Length && trimmed[i] is 'e' or 'E')
        {
            var j = i + 1;
            var start = j;
            if (j < trimmed.Length && trimmed[j] is '+' or '-') j++;
            var digitsStart = j;
            while (j < trimmed.Length && (char.IsAsciiDigit(trimmed[j]) || (numeric && trimmed[j] == '_' && j > digitsStart && j + 1 < trimmed.Length && char.IsAsciiDigit(trimmed[j + 1])))) j++;
            if (j == digitsStart) return null;
            if (!long.TryParse(trimmed.Substring(start, j - start).Replace("_", "", StringComparison.Ordinal), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out exponent))
                return null;
            i = j;
        }
        if (i != trimmed.Length) return null;
        if (numeric && !FitsNumeric(digitsBefore + digitsAfter, leadingZeros, digitsAfter, exponent, nonZero)) return null;
        return (cleaned.ToString() + "e" + exponent.ToString(CultureInfo.InvariantCulture), nonZero);
    }

    // PostgreSQL numeric_in: the scale is the digits after the point less the exponent (not below 0) and is held to 16383 for a zero
    // as for any number; the digits before the point, once the exponent has moved the point and the leading zeros are gone, are held
    // to 131072 (a zero has none); the exponent is held to int.MaxValue / 2.
    private static bool FitsNumeric(int digits, int leadingZeros, int digitsAfter, long exponent, bool nonZero)
    {
        if (exponent > MaxExponent || exponent < -MaxScale) return false;
        if (Math.Max(0, digitsAfter - exponent) > MaxScale) return false;
        return !nonZero || digits - leadingZeros + exponent - digitsAfter <= MaxWholeDigits;
    }
}
