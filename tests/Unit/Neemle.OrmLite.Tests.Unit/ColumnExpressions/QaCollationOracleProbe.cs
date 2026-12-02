using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Text;
using Neemle.OrmLite.Sqlite;
using Xunit.Abstractions;

namespace Neemle.OrmLite.Tests.Unit.ColumnExpressions;

// QA probe for ORML-280 (delta 3b99bf3b): not part of the product, QA branches only. An independent exact oracle (BigInteger, no code of the
// library) judges SqliteDecimal.Compare over every text SqliteJsonInput.NumericText hands over, and NumericText against what it was given.
public sealed class QaCollationOracleProbe(ITestOutputHelper output)
{
    // value = Mantissa * 10^Exponent, independent of the library.
    private static (BigInteger Mantissa, BigInteger Exponent) Read(string text)
    {
        var s = text;
        var negative = s.StartsWith('-');
        if (s[0] is '+' or '-') s = s[1..];
        var exponent = BigInteger.Zero;
        var e = s.IndexOfAny(['e', 'E']);
        if (e >= 0)
        {
            exponent = BigInteger.Parse(s[(e + 1)..], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
            s = s[..e];
        }
        var point = s.IndexOf('.', StringComparison.Ordinal);
        var fraction = point >= 0 ? s.Length - point - 1 : 0;
        s = s.Replace(".", "", StringComparison.Ordinal);
        var mantissa = s.Length == 0 ? BigInteger.Zero : BigInteger.Parse(s, CultureInfo.InvariantCulture);
        return (negative ? -mantissa : mantissa, exponent - fraction);
    }

    private sealed record P(string Text, int Sign, BigInteger Abs, int Length, BigInteger Exponent);

    private static P Parse(string text)
    {
        var (m, e) = Read(text);
        var abs = BigInteger.Abs(m);
        return new P(text, m.Sign, abs, abs.IsZero ? 0 : abs.ToString(CultureInfo.InvariantCulture).Length, e);
    }

    // Exact: compare by sign, then by order of magnitude (digit count + exponent), then by aligned digits (the alignment is at most the digit counts apart).
    private static int Oracle(P a, P b)
    {
        if (a.Sign != b.Sign) return a.Sign.CompareTo(b.Sign);
        if (a.Sign == 0) return 0;
        var ta = a.Length + a.Exponent;
        var tb = b.Length + b.Exponent;
        int magnitude;
        if (ta != tb) magnitude = ta.CompareTo(tb);
        else
        {
            var low = BigInteger.Min(a.Exponent, b.Exponent);
            var x = a.Abs * BigInteger.Pow(10, (int)(a.Exponent - low));
            var y = b.Abs * BigInteger.Pow(10, (int)(b.Exponent - low));
            magnitude = x.CompareTo(y);
        }
        return a.Sign > 0 ? magnitude : -magnitude;
    }

    private static int Oracle(string a, string b) => Oracle(Parse(a), Parse(b));

    private static readonly long[] Exponents =
    [
        0, 1, 2, 3, 5, 9, 10, 27, 28, 29, 30, 40, 99, 100, 1000, 9998, 9999, 10000, 10001, 10002, 16381, 16382, 16383, 16384, 16385, 20000, 65536,
        131070, 131071, 131072, 131073, 131075, 262144, 1000000, 1073741821, 1073741822, 1073741823, 1073741824, 2147483647, 4294967296,
        99999999999, 99999999999999999, 100000000000000000, 100000000000000001, 999999999999999999,
    ];

    private static string Digits(Random r, int max)
    {
        var length = r.Next(0, max + 1);
        var sb = new StringBuilder();
        for (var i = 0; i < length; i++)
            sb.Append(r.Next(4) == 0 ? (char)('0' + r.Next(10)) : r.Next(3) == 0 ? '0' : (char)('1' + r.Next(9)));
        return sb.ToString();
    }

    private static string RandomInput(Random r)
    {
        var sb = new StringBuilder();
        if (r.Next(3) == 0) sb.Append(' ');
        var sign = r.Next(5);
        if (sign == 0) sb.Append('-');
        else if (sign == 1) sb.Append('+');
        var whole = Digits(r, r.Next(8) == 0 ? 60 : 8);
        if (r.Next(6) == 0) whole = new string('0', r.Next(1, 30)) + whole;
        if (r.Next(12) == 0 && whole.Length > 2) whole = whole.Insert(r.Next(1, whole.Length - 1), "_");
        sb.Append(whole);
        if (r.Next(2) == 0)
        {
            sb.Append('.');
            var fraction = Digits(r, r.Next(8) == 0 ? 60 : 8);
            if (r.Next(6) == 0) fraction = new string('0', r.Next(1, 40)) + fraction;
            sb.Append(fraction);
        }
        if (r.Next(10) < 7)
        {
            var exponent = Exponents[r.Next(Exponents.Length)];
            sb.Append(r.Next(2) == 0 ? 'e' : 'E');
            var es = r.Next(3);
            if (r.Next(2) == 0) sb.Append('-');
            else if (es == 0) sb.Append('+');
            sb.Append(exponent.ToString(CultureInfo.InvariantCulture));
        }
        if (r.Next(3) == 0) sb.Append(" \t");
        return sb.ToString();
    }

    private static List<string> Pool(int random)
    {
        var r = new Random(280522);
        var pool = new HashSet<string>(StringComparer.Ordinal);
        string[] curated =
        [
            "0", "-0", "0e5", "0.000", "0e-5", "-0e5", "0.0e-16383", "0e1073741823", "1", "-1", "+1", "10", "9", "5", "7.25", "0.5", ".5", "5.", "1e1", "1e0", "1e-1",
            "1e20000", "1e100000", "1e131071", "0.5e10001", "5e10000", "1e10001", "9e10000", "1e10000", "9.99e9999", "1e-16383", "-1e-16383", "1e-16382", "15e-16383",
            "1000e-3", "1e3", "79228162514264337593543950335", "-79228162514264337593543950335", "0.0000000000000000000000000001", "-0.0000000000000000000000000001",
            "12345678901234567890.123456789", "123456789012345678901234567890", "0x1F", "0b101", "0o17", "-0x10", "0x_1F", "1_000.0_1", " 12 ", "1e1_0",
            new string('9', 131072), "1" + new string('0', 131071), "-" + new string('9', 131072), "0." + new string('0', 16382) + "1", "1." + new string('0', 16383),
        ];
        foreach (var c in curated)
            if (SqliteJsonInput.NumericText(c) is { } t) pool.Add(t);
        // Also plain decimal texts as a decimal column stores them (the fast path of the collation).
        for (var i = 0; i < 120; i++)
        {
            var s = (r.Next(5) == 0 ? "-" : "") + Digits(r, 14) + (r.Next(2) == 0 ? "." + Digits(r, 13) : "");
            if (s.Length is 0 or 1 && !char.IsAsciiDigit(s.FirstOrDefault())) continue;
            if (s is "-" or "" or "." or "-.") continue;
            if (SqliteJsonInput.NumericText(s) is not null) pool.Add(s.Trim());
        }
        for (var i = 0; i < random; i++)
            if (SqliteJsonInput.NumericText(RandomInput(r)) is { } t && t.Length < 400) pool.Add(t);
        return [.. pool];
    }

    [Fact(DisplayName = "QA oracle: Compare agrees with exact arithmetic, antisymmetric, equal for equal values, over every text the reader hands over")]
    public void Compare_equals_the_oracle()
    {
        var pool = Pool(900);
        var parsed = pool.Select(Parse).ToArray();
        output.WriteLine($"QAPROBE pool={pool.Count} (longest {pool.Max(t => t.Length)})");
        var failures = new StringBuilder();
        var count = 0;
        long checks = 0;
        for (var i = 0; i < pool.Count; i++)
            for (var j = 0; j < pool.Count; j++)
            {
                checks++;
                var expected = Math.Sign(Oracle(parsed[i], parsed[j]));
                var actual = Math.Sign(SqliteDecimal.Compare(pool[i], pool[j]));
                if (expected != actual && count++ < 40) failures.AppendLine($"{Show(pool[i])} vs {Show(pool[j])} oracle {expected} collation {actual}");
                if (j <= i && Math.Sign(SqliteDecimal.Compare(pool[j], pool[i])) != -actual && count++ < 40) failures.AppendLine($"antisymmetry {Show(pool[i])} {Show(pool[j])}");
            }
        output.WriteLine($"QAPROBE pairs={checks} failures={count}");
        Assert.True(count == 0, failures.ToString());
    }

    [Fact(DisplayName = "QA oracle: Compare is transitive on a tie-heavy pool")]
    public void Compare_is_transitive()
    {
        var pool = Pool(300);
        var r = new Random(7);
        // Tie-heavy: add other spellings of the same values.
        var extra = new List<string>();
        foreach (var p in pool.Take(150))
        {
            if (p.Contains('e', StringComparison.Ordinal)) continue;
            extra.Add(p + "e0");
            extra.Add(p.TrimStart('-') is var u && !u.Contains('.', StringComparison.Ordinal) ? (p.StartsWith('-') ? "-" : "") + "0" + u : p);
        }
        pool.AddRange(extra);
        var arr = pool.OrderBy(_ => r.Next()).Take(260).ToArray();
        var cmp = new int[arr.Length, arr.Length];
        for (var i = 0; i < arr.Length; i++)
            for (var j = 0; j < arr.Length; j++)
                cmp[i, j] = Math.Sign(SqliteDecimal.Compare(arr[i], arr[j]));
        var bad = 0;
        for (var i = 0; i < arr.Length; i++)
            for (var j = 0; j < arr.Length; j++)
                for (var k = 0; k < arr.Length; k++)
                    if (cmp[i, j] <= 0 && cmp[j, k] <= 0 && cmp[i, k] > 0) bad++;
        output.WriteLine($"QAPROBE transitivity n={arr.Length} violations={bad}");
        Assert.Equal(0, bad);
    }

    [Fact(DisplayName = "QA oracle: equal values in every spelling compare equal")]
    public void Spellings_of_one_value_compare_equal()
    {
        string[][] groups =
        [
            ["0", "-0", "+0", "0.0", "0.000", "0e5", "-0e-5", "0e1073741823", "00", ".0", "0.", "0E0", "000.000e99"],
            ["1", "1.0", "1.00", "01", "+1", "1e0", "10e-1", "0.1e1", "100e-2", "0.001e3", "1.e0", "0001.000e0"],
            ["-5", "-5.0", "-05", "-0.5e1", "-50e-1", "-5e0", "-.5e1"],
            ["1e20000", "10e19999", "0.1e20001", "1.0e20000", "1000e19997", "0.00001e20005", "00001e20000"],
            ["1e-20000", "10e-20001", "0.1e-19999", "100e-20002", "0.0001e-19996"],
            ["1e1073741822", "10e1073741821", "0.1e1073741823"],
            ["1e99999999999999999", "10e99999999999999998"],
            ["12345678901234567890.1234567890", "12345678901234567890.123456789", "123456789012345678901234567890e-10"],
        ];
        foreach (var g in groups)
            foreach (var a in g)
                foreach (var b in g)
                    Assert.True(SqliteDecimal.Compare(a, b) == 0, $"{a} vs {b}: {SqliteDecimal.Compare(a, b)} (oracle {Oracle(a, b)})");
    }

    [Fact(DisplayName = "QA oracle: the text NumericText hands over spells the number its input spelled")]
    public void Reader_text_is_the_input_value()
    {
        var r = new Random(522);
        var bad = new StringBuilder();
        var n = 0;
        var read = 0;
        for (var i = 0; i < 6000; i++)
        {
            var input = RandomInput(r);
            var text = SqliteJsonInput.NumericText(input);
            n++;
            if (text is null) continue;
            read++;
            var plain = input.Trim(' ', '\t').Replace("_", "", StringComparison.Ordinal);
            if (plain.StartsWith('0') || plain.StartsWith("-0", StringComparison.Ordinal) || plain.StartsWith("+0", StringComparison.Ordinal) || true)
            {
                if (Oracle(plain, text) != 0 && n < 100000) bad.AppendLine($"{Show(input)} -> {Show(text)}");
            }
        }
        output.WriteLine($"QAPROBE reader inputs={n} read={read}");
        Assert.True(bad.Length == 0, bad.ToString());
        foreach (var (input, expected) in new[] { ("0x1F", "31"), ("-0x10", "-16"), ("0b101", "5"), ("0o17", "15"), ("0x_1F", null as string), ("0x1_F", "31"), ("1_000.0_1", "1000.01e0") })
        {
            var text = SqliteJsonInput.NumericText(input);
            output.WriteLine($"QAPROBE spelling {input} -> {text ?? "null"}");
            if (expected is not null && text is not null) Assert.Equal(0, Oracle(expected, text));
        }
    }

    [Fact(DisplayName = "QA oracle: non-number text (documented ordinal) and the cycle it can make")]
    public void Non_number_text_is_ordinal()
    {
        // Documented: a text that is no number is ordered as text. Records whether the whole order stays transitive when it is mixed with numbers.
        var a = "10"; var b = "9"; var t = "5x";
        output.WriteLine($"QAPROBE mixed 9<10:{SqliteDecimal.Compare(b, a) < 0} 10<5x:{SqliteDecimal.Compare(a, t) < 0} 5x<9:{SqliteDecimal.Compare(t, b) < 0}");
    }

    [Fact(DisplayName = "QA oracle: cost of the collation and the reader on 131072-digit texts")]
    public void Costs()
    {
        var big = SqliteJsonInput.NumericText(new string('9', 131072))!;
        var big2 = SqliteJsonInput.NumericText("1" + new string('0', 131071))!;
        var small = "7.25";
        foreach (var (name, f) in new (string, Func<int>)[]
        {
            ("compare big/small", () => SqliteDecimal.Compare(big, small)),
            ("compare big/big", () => SqliteDecimal.Compare(big, big2)),
            ("compare big/big equal", () => SqliteDecimal.Compare(big, big)),
            ("reader 131072 nines", () => SqliteJsonInput.NumericText(new string('9', 131072)) is null ? 0 : 1),
            ("reader 200000 zeros+1", () => SqliteJsonInput.NumericText(new string('0', 200000) + "1") is null ? 0 : 1),
            ("reader 0x 110000 f (refused)", () => SqliteJsonInput.NumericText("0x" + new string('f', 110000)) is null ? 0 : 1),
            ("reader 0x 100000 f below", () => SqliteJsonInput.NumericText("0x" + new string('f', 100000)) is null ? 0 : 1),
            ("reader 0b 435000 ones", () => SqliteJsonInput.NumericText("0b" + new string('1', 435000)) is null ? 0 : 1),
            ("reader 0o 140000 sevens", () => SqliteJsonInput.NumericText("0o" + new string('7', 140000)) is null ? 0 : 1),
            ("reader 5M digits", () => SqliteJsonInput.NumericText(new string('1', 5_000_000)) is null ? 0 : 1),
            ("reader 5M zeros then 1", () => SqliteJsonInput.NumericText(new string('0', 5_000_000) + "1") is null ? 0 : 1),
            ("reader 5M zeros fraction", () => SqliteJsonInput.NumericText("0." + new string('0', 5_000_000)) is null ? 0 : 1),
        })
        {
            var w = Stopwatch.StartNew();
            var N = name.Contains("0b") || name.Contains("0o") || name.Contains("0x") ? 1 : 5;
            for (var i = 0; i < N; i++) f();
            output.WriteLine($"QAPROBE cost {name}: {w.Elapsed.TotalMilliseconds / N:F2} ms/call");
        }
        var inList = new Stopwatch();
        inList.Start();
        var hits = 0;
        for (var i = 0; i < 2000; i++) hits += SqliteDecimal.Compare(big, "1" + i) > 0 ? 1 : 0;
        output.WriteLine($"QAPROBE cost 2000 compares big vs short (an IN list of 2000 against one 131072-digit member): {inList.Elapsed.TotalMilliseconds:F0} ms, hits {hits}");
    }

    [Fact(DisplayName = "QA oracle: underscores in a radix spelling do not count against the digit cap")]
    public void Underscores_do_not_count()
    {
        Assert.NotNull(SqliteJsonInput.NumericText("0b" + string.Concat(Enumerable.Repeat("1_", 217707)) + "1"));
        Assert.NotNull(SqliteJsonInput.NumericText("0x" + string.Concat(Enumerable.Repeat("f_", 60000)) + "f"));
        Assert.Null(SqliteJsonInput.NumericText("0b" + new string('1', 435412)));
    }

    private static string Show(string s) => s.Length > 40 ? s[..16] + "...(" + s.Length + ")" : s;
}

