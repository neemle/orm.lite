// Provenance (section 803.8): ORML-280, FULL, round 1 (fix-verification pass on head 3b99bf3b). Attempts written by the lane that runs the pass (not reviewer-authored).
using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using Neemle.OrmLite.Sqlite;
using Xunit.Abstractions;

namespace Neemle.OrmLite.Tests.Unit.ColumnExpressions;

public sealed class AttackR4CollationOracleTests(ITestOutputHelper output)
{
    // Independent reading of a number text: signed integer mantissa, the count of its digits once leading zeros are gone, and a power of ten.
    private sealed record Reading(BigInteger Mantissa, int Digits, BigInteger Exponent)
    {
        internal int Sign => Mantissa.Sign;

        // Where the leading digit stands: the number is below 10^Position and not below 10^(Position - 1).
        internal BigInteger Position => Digits + Exponent;
    }

    private static readonly Dictionary<string, Reading> Cache = [];

    private static Reading Read(string text)
    {
        if (Cache.TryGetValue(text, out var known)) return known;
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
        var all = s.Replace(".", "", StringComparison.Ordinal);
        var mantissa = BigInteger.Parse(all, CultureInfo.InvariantCulture);
        var digits = all.TrimStart('0').Length;
        var reading = new Reading(negative ? -mantissa : mantissa, digits, exponent - fraction);
        Cache[text] = reading;
        return reading;
    }

    // Order by the sign, then the position of the leading digit, then the aligned integers: no power of ten beyond the digit-count difference is built.
    private static int Oracle(string left, string right)
    {
        var a = Read(left);
        var b = Read(right);
        if (a.Sign != b.Sign) return a.Sign.CompareTo(b.Sign);
        if (a.Sign == 0) return 0;
        if (a.Position != b.Position) return a.Sign * a.Position.CompareTo(b.Position);
        var low = BigInteger.Min(a.Exponent, b.Exponent);
        return (a.Mantissa * BigInteger.Pow(10, (int)(a.Exponent - low))).CompareTo(b.Mantissa * BigInteger.Pow(10, (int)(b.Exponent - low)));
    }

    private static string Digits(Random random, int count)
    {
        var chars = new char[count];
        for (var i = 0; i < count; i++) chars[i] = (char)('0' + (random.Next(4) == 0 ? 0 : random.Next(10)));
        return new string(chars);
    }

    private static string Generate(Random random)
    {
        var sign = random.Next(5) switch { 0 => "-", 1 => "+", 2 => "-", _ => string.Empty };
        var whole = Digits(random, random.Next(0, 14));
        var fraction = random.Next(3) == 0 ? string.Empty : "." + Digits(random, random.Next(0, 14));
        if (whole.Length == 0 && fraction.Length <= 1) whole = Digits(random, 1);
        var exponent = random.Next(6) switch
        {
            0 or 1 or 2 => string.Empty,
            3 => "e" + random.Next(-30, 31).ToString(CultureInfo.InvariantCulture),
            4 => "E" + (random.Next(2) == 0 ? "+" : "-") + random.Next(0, 300).ToString(CultureInfo.InvariantCulture),
            _ => "e" + (random.Next(2) == 0 ? "-" : string.Empty) + random.NextInt64(0, 100_000_000_000_000_000L).ToString(CultureInfo.InvariantCulture),
        };
        return sign + whole + fraction + exponent;
    }

    private static List<string> Corpus()
    {
        var random = new Random(8031);
        var list = new List<string>();
        string[] fixedTexts =
        [
            "0", "-0", "+0", "0.000", "0e5", "-0e-5", "00000", "0.0e99999999999999999", "1", "-1", "+1", ".5", "5.", "-.5", "+.5e1",
            "9999999999999999999999999999", "-9999999999999999999999999999", "79228162514264337593543950335", "-79228162514264337593543950335",
            "0.0000000000000000000000000001", "-0.0000000000000000000000000001", "0.00000000000000000000000000001",
            "1e17", "1e16", "9e16", "1e-17", "1e99999999999999999", "1e-99999999999999999", "9e99999999999999998", "10e99999999999999998",
            "1e100000000000000", "1e-100000000000000", "123456789012345678901234567890e-10", "1" + new string('0', 28), "1" + new string('0', 27),
            "0." + new string('0', 26) + "1", "0." + new string('0', 27) + "1", "-" + new string('9', 27), "-" + new string('9', 28), "-" + new string('9', 29),
        ];
        list.AddRange(fixedTexts);
        for (var i = 0; i < 900; i++) list.Add(Generate(random));
        return list;
    }

    [Fact(DisplayName = "ATTACK R4-A1 the collation agrees with an exact reading of every pair of a generated corpus of number texts")]
    public void Compare_agrees_with_an_independent_exact_reading()
    {
        var corpus = Corpus();
        var failures = new List<string>();
        foreach (var a in corpus)
            foreach (var b in corpus)
            {
                var expected = Math.Sign(Oracle(a, b));
                var actual = Math.Sign(SqliteDecimal.Compare(a, b));
                if (expected != actual && failures.Count < 20) failures.Add($"{Show(a)} vs {Show(b)}: expected {expected} got {actual}");
            }
        Assert.Empty(failures);
    }

    [Fact(DisplayName = "ATTACK R4-A1b the collation agrees with an exact reading on texts of 131072 digits against the corpus")]
    public void Compare_agrees_on_the_longest_texts()
    {
        string[] big = [new string('9', 131_072), "1" + new string('0', 131_071), "0." + new string('0', 16_382) + "1", new string('9', 131_071) + "8", "-" + new string('9', 131_072)];
        var small = Corpus().Take(150).ToList();
        var failures = new List<string>();
        foreach (var a in big)
            foreach (var b in big.Concat(small))
                if (Math.Sign(Oracle(a, b)) != Math.Sign(SqliteDecimal.Compare(a, b)) && failures.Count < 20) failures.Add($"{Show(a)} vs {Show(b)}");
        Assert.Empty(failures);
    }

    [Fact(DisplayName = "ATTACK R4-A2 a number text and the same number padded across the 28-character gate compare equal and order alike")]
    public void The_fast_path_and_the_exact_path_agree_across_the_gate()
    {
        var random = new Random(8032);
        var failures = new List<string>();
        for (var i = 0; i < 3000; i++)
        {
            var text = Generate(random);
            if (text.Contains('e', StringComparison.OrdinalIgnoreCase)) continue;
            var padded = (text[0] is '+' or '-' ? text[..1] : string.Empty) + new string('0', random.Next(1, 40)) + text.TrimStart('+', '-');
            var other = Generate(random);
            if (other.Contains('e', StringComparison.OrdinalIgnoreCase)) continue;
            var viaText = Math.Sign(SqliteDecimal.Compare(text, other));
            var viaPadded = Math.Sign(SqliteDecimal.Compare(padded, other));
            if (SqliteDecimal.Compare(text, padded) != 0 || viaText != viaPadded)
                failures.Add($"{Show(text)} = {Show(padded)} should hold, vs {Show(other)}: {viaText} and {viaPadded}");
        }
        Assert.Empty(failures);
    }

    [Fact(DisplayName = "ATTACK R4-A3 beyond an exponent of 10^17 the order stays a total preorder (reflexive, antisymmetric, transitive, equal texts alike)")]
    public void The_clamp_keeps_a_total_preorder()
    {
        string[] texts =
        [
            "1e99999999999999999", "1e100000000000000000", "1e100000000000000001", "2e100000000000000000", "9e100000000000000001",
            "1e999999999999999999", "1e100000000000000000000", "1e9223372036854775807", "1e9223372036854775808", "1e18446744073709551616",
            "-1e100000000000000000", "-2e100000000000000000", "-1e100000000000000001", "1e-100000000000000000", "1e-100000000000000001",
            "2e-100000000000000000", "1e-99999999999999999999", "0e100000000000000000000", "5", "-5", "0", "1e5", "1e-5", "10e99999999999999999",
        ];
        var failures = new List<string>();
        foreach (var a in texts)
        {
            if (SqliteDecimal.Compare(a, a) != 0) failures.Add($"{a} is not equal to itself");
            foreach (var b in texts)
            {
                if (Math.Sign(SqliteDecimal.Compare(a, b)) != -Math.Sign(SqliteDecimal.Compare(b, a))) failures.Add($"antisymmetry {a} {b}");
                foreach (var c in texts)
                {
                    var ab = SqliteDecimal.Compare(a, b);
                    var bc = SqliteDecimal.Compare(b, c);
                    var ac = SqliteDecimal.Compare(a, c);
                    if (ab <= 0 && bc <= 0 && ac > 0) failures.Add($"transitivity {a} <= {b} <= {c} but {a} > {c}");
                    if (ab == 0 && Math.Sign(SqliteDecimal.Compare(a, c)) != Math.Sign(SqliteDecimal.Compare(b, c))) failures.Add($"equal-class {a} = {b} vs {c}");
                }
            }
        }
        Assert.Empty(failures.Take(20));
    }

    [Fact(Skip = "HELD (section 803.8): ORML-524 owes the fix; routing record comment a146e574-0cad-43ed-8a01-b72a52a78038 on ORML-524 (ORML-280 FULL pass on head 3b99bf3b, round 1, finding R4-02 and R4-03)", DisplayName = "ATTACK R4-A4 a text that decimal.TryParse reads and the exact path does not (a trailing NUL) orders alike against every text of the other path")]
    public void A_trailing_nul_keeps_equal_texts_equal()
    {
        var failures = new List<string>();
        string[] others = ["0000000000000000000000000000002", "0.5000000000000000000000000000001", "2000000000000000000000000000000", "10000000000000000000000000000000", "1.00000000000000000000000000000"];
        foreach (var other in others)
            if (SqliteDecimal.Compare("1\0", "1") == 0 && Math.Sign(SqliteDecimal.Compare("1\0", other)) != Math.Sign(SqliteDecimal.Compare("1", other)))
                failures.Add($"'1\\0' = '1' but against {other}: {SqliteDecimal.Compare("1\0", other)} and {SqliteDecimal.Compare("1", other)}");
// The decimal CHECK of a column admits such a text (reachability, shown before the assertion).
        output.WriteLine("orm_decimal_fits('1 NUL', 10, 2) = " + SqliteDecimal.Fits("1\0", 10, 2));
        Assert.Empty(failures);
    }

    [Fact(Skip = "HELD (section 803.8): ORML-524 owes the fix; routing record comment a146e574-0cad-43ed-8a01-b72a52a78038 on ORML-524 (ORML-280 FULL pass on head 3b99bf3b, round 1, finding R4-02 and R4-03)", DisplayName = "ATTACK R4-A5 one compare of two 131072-digit texts allocates at most a small multiple of nothing (no copy of either text)")]
    public void A_compare_of_the_longest_texts_does_not_copy_them()
    {
        var left = new string('7', 131_072);
        var right = new string('7', 131_071) + "8";
        for (var i = 0; i < 3; i++) SqliteDecimal.Compare(left, right);
        var before = GC.GetAllocatedBytesForCurrentThread();
        const int calls = 50;
        var clock = Stopwatch.StartNew();
        for (var i = 0; i < calls; i++) SqliteDecimal.Compare(left, right);
        clock.Stop();
        var perCall = (GC.GetAllocatedBytesForCurrentThread() - before) / calls;
        output.WriteLine($"per compare of two 131072-digit texts: {perCall} bytes, {clock.Elapsed.TotalMilliseconds / calls:F3} ms");
        Assert.True(perCall < 4096, $"a compare of two 131072-digit texts allocated {perCall} bytes");
    }

    [Fact(DisplayName = "ATTACK R4-A6 the reader keeps the value of the text it accepts (separators and spaces aside) and its text orders like the value")]
    public void The_reader_text_has_the_value_of_the_member()
    {
        string[] members =
        [
            "1_000.0_1", " 12 ", "+12", "-.5e1", ".5", "5.", "1E5", "1e+5", "1e1_0", "0.000123e3", "000123", "-0000.000", "9e131071", "0x1F", "-0o17", "+0b1_01", "0xFFFFFFFFFFFFFFFFFFFF",
            "123456789012345678901234567890.123456789012345678901234567890", "0e1073741823", "-0e5", "1e-16383", "0.1e-16382",
        ];
        var failures = new List<string>();
        foreach (var member in members)
        {
            var text = SqliteJsonInput.NumericText(member);
            if (text is null) { failures.Add($"{Show(member)} read as missing"); continue; }
            var plain = member.Trim().Replace("_", "", StringComparison.Ordinal);
            var radix = plain.TrimStart('+', '-');
            if (radix.Length > 1 && radix[0] == '0' && radix[1] is 'x' or 'X' or 'o' or 'O' or 'b' or 'B')
            {
                var value = radix[1] switch
                {
                    'x' or 'X' => BigInteger.Parse("0" + radix[2..], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture),
                    'o' or 'O' => radix[2..].Aggregate(BigInteger.Zero, (acc, c) => acc * 8 + (c - '0')),
                    _ => radix[2..].Aggregate(BigInteger.Zero, (acc, c) => acc * 2 + (c - '0')),
                };
                plain = (plain[0] == '-' ? "-" : string.Empty) + value.ToString(CultureInfo.InvariantCulture);
            }
            if (Oracle(text, plain) != 0) failures.Add($"{Show(member)} read as {Show(text)}, which is not its value");
        }
        Assert.Empty(failures);
    }

    [Fact(DisplayName = "ATTACK R4-A7 reading a member of the longest admitted text, and refusing one a little longer, costs time and memory in proportion to its length")]
    public void The_reader_is_linear_at_the_longest_texts()
    {
        var admitted = new string('9', 131_072);
        var refused = new string('9', 131_073);
        var wide = "0." + new string('0', 16_382) + "1";
        var mixed = new string('1', 100_000) + "." + new string('2', 16_383);
        foreach (var (name, text) in new[] { ("admitted", admitted), ("refused", refused), ("fraction", wide), ("whole and fraction", mixed) })
        {
            for (var i = 0; i < 3; i++) SqliteJsonInput.NumericText(text);
            var before = GC.GetAllocatedBytesForCurrentThread();
            var clock = Stopwatch.StartNew();
            const int calls = 20;
            for (var i = 0; i < calls; i++) SqliteJsonInput.NumericText(text);
            clock.Stop();
            var bytes = (GC.GetAllocatedBytesForCurrentThread() - before) / calls;
            output.WriteLine($"{name}: {text.Length} chars, {clock.Elapsed.TotalMilliseconds / calls:F3} ms, {bytes} bytes per read");
            Assert.True(clock.Elapsed.TotalMilliseconds / calls < 50, $"{name} took {clock.Elapsed.TotalMilliseconds / calls:F1} ms per read");
            Assert.True(bytes < 12L * text.Length, $"{name} allocated {bytes} bytes for {text.Length} chars");
        }
    }

    private static string Show(string text) => text.Length > 40 ? text[..20] + "...(" + text.Length + ")" : text.Replace("\0", "\\0", StringComparison.Ordinal);
}
