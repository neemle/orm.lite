// Provenance (section 803.8): ORML-280, FULL, round 1 (fix-verification pass on head 3b99bf3b). Attempt written by the lane that runs the pass (not reviewer-authored).
using System.Numerics;
using System.Text;
using System.Text.Json;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Npgsql;

namespace Neemle.OrmLite.Tests.Integration.ColumnExpressions;

// Attack: a JSON string member in ANY spelling over small alphabets (every string up to four characters), at every limit of numeric
// (exponent, scale, digits before the point, radix spellings, around 10^131072), and every re-spelling of a literal, read in Number
// order and compared with decimal literals, selects the same rows on SQLite as on PostgreSQL (pg_input_is_valid and ::numeric are the reference).
public sealed class AttackR4SpellingDifferentialTests
{
    private static IEnumerable<string> Strings(string alphabet, int maxLength)
    {
        var level = new List<string> { string.Empty };
        for (var length = 1; length <= maxLength; length++)
        {
            level = level.SelectMany(prefix => alphabet.Select(c => prefix + c)).ToList();
            foreach (var s in level) yield return s;
        }
    }

    private static string Zeros(int count) => new('0', count);

    // The digits of 10^131072 (and one less) in the radix of a 0x, 0o or 0b spelling.
    private static (string Below, string At) RadixAroundTheLimit(char radix)
    {
        var limit = BigInteger.Pow(10, 131_072);
        string Hex(BigInteger v) => v.ToString("x", System.Globalization.CultureInfo.InvariantCulture).TrimStart('0');
        string Bits(BigInteger v) => string.Concat(Hex(v).Select(c => Convert.ToString(Convert.ToInt32(c.ToString(), 16), 2).PadLeft(4, '0'))).TrimStart('0');
        string Octal(BigInteger v)
        {
            var bits = Bits(v);
            bits = bits.PadLeft((bits.Length + 2) / 3 * 3, '0');
            var sb = new StringBuilder();
            for (var i = 0; i < bits.Length; i += 3) sb.Append((char)('0' + Convert.ToInt32(bits.Substring(i, 3), 2)));
            return sb.ToString().TrimStart('0');
        }
        return radix switch
        {
            'x' => ("0x" + Hex(limit - 1), "0x" + Hex(limit)),
            'o' => ("0o" + Octal(limit - 1), "0o" + Octal(limit)),
            _ => ("0b" + Bits(limit - 1), "0b" + Bits(limit)),
        };
    }

    private static List<string> BuildTexts()
    {
        var all = new HashSet<string>(StringComparer.Ordinal);
        foreach (var s in Strings("019.e+-_ ", 4)) all.Add(s);
        foreach (var s in Strings("01xbof_-", 4)) all.Add(s);
        foreach (var s in Strings("1 \t\n\v\f\r.-", 3)) all.Add(s);

        // Mantissa spellings against exponents around every limit.
        string[] mantissas = ["0", "0.0", "1", ".1", "1.", "0.1", "10", "1.5", "0.0001", "100.0", "00012", "9.99"];
        var exponents = new List<string> { "", "0", "+0", "-0", "1", "-1", "5", "+5", "0000000000000000000005", "1_0", "1__0", "_5", "5_", "-_5" };
        foreach (var around in new long[] { 16_383, 131_072, 131_071, 1_073_741_823, 2_147_483_647, 4_294_967_296, 9_223_372_036_854_775_807 })
            for (var d = -4; d <= 4; d++)
            {
                exponents.Add((around + d).ToString(System.Globalization.CultureInfo.InvariantCulture));
                exponents.Add("-" + (around + d).ToString(System.Globalization.CultureInfo.InvariantCulture));
            }
        exponents.AddRange(["9223372036854775808", "-9223372036854775808", "99999999999999999999", "-99999999999999999999", "1073741822", "1073741824", "2147483648"]);
        foreach (var m in mantissas)
            foreach (var x in exponents)
                foreach (var sign in new[] { "", "-", "+" })
                    foreach (var e in new[] { "e", "E" })
                        all.Add(sign + m + (x.Length == 0 ? string.Empty : e + x));

        // Digit counts around the limits, moved by an exponent.
        foreach (var k in new[] { 0, 10, 1_000, 100_000 })
            for (var total = 131_068; total <= 131_076; total++)
                if (total - k >= 0 && k + 1 <= total)
                {
                    all.Add("1" + Zeros(k) + "e" + (total - k - 1));
                    all.Add("-1" + Zeros(k) + "e" + (total - k - 1));
                    all.Add("." + "1" + Zeros(k) + "e" + (total - k));
                }
        foreach (var scale in new[] { 16_380, 16_381, 16_382, 16_383, 16_384, 16_385 })
        {
            all.Add("0." + Zeros(scale - 1) + "1");
            all.Add("1e-" + scale);
            all.Add("0." + Zeros(scale - 1) + "1e0");
            all.Add("0." + Zeros(scale - 1) + "10e0");
            all.Add("0.1e-" + (scale - 1));
            all.Add("1." + Zeros(scale));
            all.Add("1." + Zeros(scale + 10) + "e10");
            all.Add("0." + Zeros(scale));
            all.Add("0e-" + scale);
            all.Add("0." + Zeros(scale) + "e" + scale);
        }
        foreach (var whole in new[] { 131_070, 131_071, 131_072, 131_073, 131_074 })
        {
            all.Add(new string('9', whole));
            all.Add("1" + Zeros(whole - 1));
            all.Add(Zeros(300_000) + "1" + Zeros(whole - 1));
            all.Add(new string('9', whole - 2) + "." + "99");
        }

        // Every re-spelling of a literal's value, so equality is decided at the literal itself.
        foreach (var value in new[] { "5", "7", "05", "79228162514264337593543950335", "79228162514264337593543950336", "79228162514264337593543950334", "1", "5000" })
            for (var m = 1; m <= value.Length + 2; m++)
            {
                var digits = value.PadRight(m, '0');
                if (digits.Length > 40) continue;
                for (var j = 0; j <= digits.Length; j++)
                {
                    var exp = value.Length - digits.Length + (digits.Length - j);
                    var core = digits[..j] + "." + digits[j..];
                    foreach (var sign in new[] { "", "+" })
                        all.Add(sign + core + (exp == 0 ? string.Empty : "e" + exp));
                    all.Add(Zeros(3) + core + (exp == 0 ? string.Empty : "e" + exp));
                    all.Add("-" + core + (exp == 0 ? string.Empty : "e" + exp));
                }
            }
        foreach (var value in new[] { "0.5", "0.0000000000000000000000000001", "0.00000000000000000000000000001" })
            for (var shift = -3; shift <= 3; shift++)
            {
                var digits = value.Replace(".", "", StringComparison.Ordinal).TrimStart('0');
                var scale = value.Length - 2;
                all.Add("0." + digits + "e" + (-scale + digits.Length + shift - shift));
                all.Add(digits + "e" + -scale);
                all.Add(digits + Zeros(shift + 3) + "e" + (-scale - shift - 3));
                all.Add("0." + Zeros(Math.Max(0, shift + 3)) + digits + "e" + (-scale + shift + 3 + digits.Length));
            }

        // Underscores, signs and separators in the ways a spelling can place them.
        string[] curated =
        [
            "1_000", "1_000.0_1", "1__000", "_1", "1_", "1_.5", "1._5", "1.5_", "1e1_0", "1e_10", "1e10_", "1e+_5", "0x_1F", "0x1_F", "0x1F_", "0x1__F", "0b_1", "0b1_", "0b1__0", "0o_7", "0o7_", "0_x1", "0x_",
            "+ 1", "- 1", "1 .5", "1. 5", "1 e5", "1e 5", "1e5 ", " 1e5", " 1", "1 ", "１", "1\u0000", "0x", "0b", "0o", "0xg", "0b2", "0o8", "-0x10", "+0b11", "0X1f", "0B1", "0O7", "- 0x1", "0x-1", "0x+1",
            "1e5.5", "1.5.5", "..5", "5..", "e", "E5", ".e5", "-.e5", "1e--5", "1e+-5", "1e-+5", "++1", "-+1", "+-1",
        ];
        foreach (var s in curated) all.Add(s);
        all.Remove("1\u0000");
        return all.Where(s => !s.Contains('\0', StringComparison.Ordinal)).ToList();
    }

    private static List<string> BuildRadixTexts()
    {
        var all = new List<string>();
        var (xBelow, xAt) = RadixAroundTheLimit('x');
        var (oBelow, oAt) = RadixAroundTheLimit('o');
        var (_, bAt) = RadixAroundTheLimit('b');
        all.AddRange([xBelow, xAt, "-" + xBelow, oBelow, oAt, bAt, xBelow[..2] + Zeros(300) + xBelow[2..], "0x" + new string('f', 108_854), "0x1" + Zeros(108_853), "0x2" + Zeros(108_853)]);
        return all;
    }

    private static readonly List<string> Texts = BuildTexts();

    private static readonly List<string> RadixTexts = BuildRadixTexts();

    private static void Build(MigrationBuilder b, string table, List<string> texts)
    {
        b.CreateTable(table, t => t.Column("id", ColumnType.Int64, false, true).JsonbColumn("doc"));
        const int chunk = 250;
        for (var from = 0; from < texts.Count; from += chunk)
            b.InsertData(
                table,
                ["id", "doc"],
                Enumerable.Range(from, Math.Min(chunk, texts.Count - from))
                    .Select(i => new object?[] { (long)(i + 1), JsonSerializer.Serialize(new Dictionary<string, string> { ["n"] = texts[i] }) })
                    .ToArray());
    }

    private sealed class Spellings : Migration
    {
        public override void Up(MigrationBuilder b) => Build(b, "atk4_sp", Texts);
    }

    private sealed class RadixSpellings : Migration
    {
        public override void Up(MigrationBuilder b) => Build(b, "atk4_rx", RadixTexts);
    }

    private static ColumnValue N() => ColumnValue.JsonKeyValue("doc", new JsonKey("n"), JsonValueOrder.Number);

    private static async Task<HashSet<long>> RowsAsync(OrmContext db, string table, ColumnPredicate predicate)
    {
        var select = new Select(
            [new ColumnRef("id")],
            new TableRef(table),
            new Where(NodeList.Of([predicate.ToNode()])),
            new OrderBy([new OrderTerm(new ColumnRef("id"), false)]));
        return (await db.RowsAsync(select, r => r.GetInt64(0))).ToHashSet();
    }

    private static string Show(string text)
    {
        var sb = new StringBuilder();
        foreach (var c in text.Length > 60 ? text[..30] + "..." + text[^10..] : text)
            sb.Append(c is < ' ' or > '~' ? "\\u" + ((int)c).ToString("x4", System.Globalization.CultureInfo.InvariantCulture) : c.ToString());
        return sb + (text.Length > 60 ? "(" + text.Length + ")" : string.Empty);
    }

    private static async Task RunAsync(string table, MigrationContribution contribution, List<string> texts, decimal[] literals)
    {
        SqliteProviderFactory.Register();
        PostgresProviderFactory.Register();
        using var files = new SqliteFiles();
        await using var lite = await OrmLite.OpenAsync(new OrmLiteOptions { Provider = "sqlite", Path = files.Path("atk4.db") });
        var server = PostgresServer.Require();
        await using (server)
        {
            var database = await server.CreateDatabaseAsync();
            await using var pg = await OrmLite.OpenAsync(new OrmLiteOptions { Provider = "postgres", ConnectionString = database, Pooling = false });
            await MigrationRunner.RunAsync(lite.DataSource, lite.Provider, [contribution]);
            await MigrationRunner.RunAsync(pg.DataSource, pg.Provider, [contribution]);

            var report = new StringBuilder();
            var disagreements = 0;
            async Task Same(string name, ColumnPredicate predicate)
            {
                var a = await RowsAsync(lite, table, predicate);
                var b = await RowsAsync(pg, table, predicate);
                if (a.SetEquals(b)) return;
                var onlyLite = a.Except(b).OrderBy(x => x).ToList();
                var onlyPg = b.Except(a).OrderBy(x => x).ToList();
                disagreements += onlyLite.Count + onlyPg.Count;
                report.Append("DISAGREE ").Append(name).Append(": sqlite-only ").Append(onlyLite.Count).Append(", postgres-only ").Append(onlyPg.Count).AppendLine();
                foreach (var id in onlyLite.Take(25)) report.Append("   sqlite-only   ").AppendLine(Show(texts[(int)id - 1]));
                foreach (var id in onlyPg.Take(25)) report.Append("   postgres-only ").AppendLine(Show(texts[(int)id - 1]));
            }

            await Same("IsNull(N)", ColumnPredicate.IsNull(N()));
            foreach (var d in literals)
            {
                var lit = ColumnValue.Decimal(d);
                await Same($"N < {d}", ColumnPredicate.Less(N(), lit));
                await Same($"N > {d}", ColumnPredicate.Greater(N(), lit));
                await Same($"N = {d}", ColumnPredicate.Equal(N(), lit));
            }

            Assert.True(disagreements == 0, $"SQLite and PostgreSQL select different rows ({texts.Count} spellings, row id = 1-based index):\n" + report);
        }

        NpgsqlConnection.ClearAllPools();
    }

    [SkippableFact(DisplayName = "ATTACK R4-E1 every spelling over small alphabets and at every limit of numeric selects the same rows on SQLite and PostgreSQL")]
    public Task Spellings_select_the_same_rows_on_both_engines() =>
        RunAsync(
            "atk4_sp",
            MigrationContribution.For<Spellings>("0001_atk4_sp", Reversibility.Reversible, overridesDown: false),
            Texts,
            [0m, 5m, -5m, 0.5m, 7m, decimal.MaxValue, decimal.MinValue, 0.0000000000000000000000000001m, 1m]);

    [SkippableFact(DisplayName = "ATTACK R4-E1b a hexadecimal, octal and binary spelling at the 131072-digit limit selects the same rows on SQLite and PostgreSQL")]
    public Task Radix_spellings_at_the_limit_select_the_same_rows_on_both_engines() =>
        RunAsync(
            "atk4_rx",
            MigrationContribution.For<RadixSpellings>("0001_atk4_rx", Reversibility.Reversible, overridesDown: false),
            RadixTexts,
            [5m, -5m]);
}
