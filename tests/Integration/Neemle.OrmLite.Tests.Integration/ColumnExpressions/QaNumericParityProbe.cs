using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Json;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Npgsql;
using Xunit.Abstractions;

namespace Neemle.OrmLite.Tests.Integration.ColumnExpressions;

// QA probe for ORML-280 (delta 3b99bf3b), QA branches only, never for merge. A JSON string member in every spelling at the limits of numeric,
// and every ordered pair of extreme members, decided on SQLite and on PostgreSQL: the row sets must be the same.
public sealed class QaNumericParityProbe(ITestOutputHelper output)
{
    private static string Z(int n) => new('0', n);

    private static List<string> Boundary()
    {
        var list = new List<string>();
        string[] prefixes = ["1", "9", "0.5", "0.0001", "15", "12345", "1.5", "10", "0", "0.0", "-1", "-0", "-0.5", "+1", "00001", "1.0", "100"];
        long[] exps =
        [
            0, 1, 3, 9999, 10000, 10001, 16380, 16381, 16382, 16383, 16384, 16385, 20000, 131066, 131067, 131068, 131069, 131070, 131071, 131072, 131073, 131074,
            131075, 131076, 131077, 1073741821, 1073741822, 1073741823, 1073741824, 1073741825, 2147483647, 2147483648, 99999999999,
        ];
        foreach (var p in prefixes)
            foreach (var e in exps)
            {
                list.Add(p + "e" + e.ToString(CultureInfo.InvariantCulture));
                list.Add(p + "e-" + e.ToString(CultureInfo.InvariantCulture));
            }
        list.AddRange(["1e+5", "1E5", "1e5.5", "1e 5", "1 e5", "1e1_0", "1e_10", "1e+1_0", "1e-1_0", "1_0e1", "1__0", "_1", "1_", "1_.5", "1._5", "1.5_", "1e5_", "e5", "1e", "1e+", ".", "-", "+.", ".e5", "0x", "0x_", "0xg", "0b2", "0o8", "0x1F", "0X1f", "0x_1F", "0x1_F", "0x1__F", "0x1F_", "-0x10", "+0b11", "0b1_0", "0o1_7", "0x1.8", "0x1e5", "0b1e5", " 12", "12 ", "\t12\n", " 12", "12 ", "\v12\f", "NaN", "Infinity", "-inf", "1 2", "--1", "+-1", "1,0", ""]);
        // digit-count edges
        foreach (var n in new[] { 131071, 131072, 131073 })
        {
            list.Add("1" + Z(n - 1));
            list.Add("-1" + Z(n - 1));
            list.Add(Z(5) + "1" + Z(n - 1));
            list.Add("1" + Z(n - 2) + ".5");
            list.Add("0.5e" + (n + 1));
        }
        foreach (var n in new[] { 16382, 16383, 16384, 16385 })
        {
            list.Add("0." + Z(n - 1) + "1");
            list.Add("1." + Z(n));
            list.Add("0." + Z(n));
            list.Add("-0." + Z(n));
            list.Add("0." + Z(n - 1) + "1e1");
            list.Add("0." + Z(n - 1) + "1e-1");
            list.Add("1" + Z(n) + "e-" + n);
            list.Add("1" + Z(n + 5) + "e-" + (n - 3));
            list.Add("0." + Z(n) + "e" + n);
            list.Add("0." + Z(n) + "e" + (n + 1));
        }
        return list;
    }

    private static List<string> Radix()
    {
        var below = (BigInteger.Pow(10, 131072) - 1).ToString("x", CultureInfo.InvariantCulture).TrimStart('0');
        var at = BigInteger.Pow(10, 131072).ToString("x", CultureInfo.InvariantCulture).TrimStart('0');
        return ["0x" + below, "-0x" + below, "0x" + at, "0x" + Z(300000) + "1f", "0x" + new string('f', 110000), "0o" + new string('7', 100000), "0o" + new string('7', 150000), "0b" + new string('1', 435411), "0b" + new string('1', 435412), "0b" + new string('1', 435413), "0b1" + Z(435411), "0b1" + Z(435412), "0b" + string.Concat(Enumerable.Repeat("1_", 217707)) + "1", "0b" + string.Concat(Enumerable.Repeat("1_", 217706)) + "1", "0x" + string.Concat(Enumerable.Repeat("f_", 60000)) + "f"];
    }

    private static List<string> Extremes() =>
    [
        "0", "-0", "0e5", "0.000", "0e-5", "0e1073741822", "0.0e-16383", "1", "1.0", "10e-1", "0.1e1", "-1", "5", "7", "7.0", "7.25", "0.5", "-0.5", ".5e1", "9", "10", "1e1", "100",
        "1e9999", "1e10000", "1e10001", "9e10000", "0.5e10001", "5e10000", "1e20000", "10e19999", "9.99e19999", "1e100000", "1e131071", "9e131071", "0.9e131072", "-1e10001", "-1e20000", "-1e131071",
        "1e-9999", "1e-10000", "1e-10001", "5e-10001", "1e-16383", "15e-16383", "1.5e-16382", "-1e-10001", "-1e-16383", "79228162514264337593543950335", "-79228162514264337593543950335",
        "0.0000000000000000000000000001", "-0.0000000000000000000000000001", "12345678901234567890.1234567890", "123456789012345678901234567890e-10", "0x1F", "31", "0b101", "1_000", "1000", "1000e-3",
    ];

    // JSON number tokens (not strings) that jsonb on PostgreSQL holds as numeric.
    private static readonly string[] NumberTokens =
    [
        "0", "-0", "1", "1.0", "1e5", "1E+5", "-1.5e-5", "1e20000", "-1e20000", "1e131071", "9e100000", "0.5e10001", "1e-10001", "1e-16383", "12345678901234567890123456789012345678901234567890", "7", "10", "9",
    ];

    private static readonly string[] Big =
    [
        new string('9', 131072), "1" + Z(131071), "-" + new string('9', 131072), Z(7000) + "1" + Z(131070) + ".5", "0." + Z(16382) + "1",
    ];

    private static void Fill(MigrationBuilder b, string table, List<(long Id, string Doc)> rows)
    {
        b.CreateTable(table, t => t.Column("id", ColumnType.Int64, false, true).JsonbColumn("doc"));
        var chunk = new List<object?[]>();
        long size = 0;
        foreach (var (id, doc) in rows)
        {
            chunk.Add([id, doc]);
            size += doc.Length;
            if (size < 300_000 && chunk.Count < 200) continue;
            b.InsertData(table, ["id", "doc"], [.. chunk]);
            chunk.Clear();
            size = 0;
        }
        if (chunk.Count > 0) b.InsertData(table, ["id", "doc"], [.. chunk]);
    }

    private static string One(string key, string member) => JsonSerializer.Serialize(new Dictionary<string, string> { [key] = member });

    private sealed class BoundTable : Migration
    {
        public override void Up(MigrationBuilder b) => Fill(b, "qa_bound", Holder.Boundary.Select((m, i) => ((long)(i + 1), One("n", m))).ToList());
    }

    private sealed class RadixTable : Migration
    {
        public override void Up(MigrationBuilder b) => Fill(b, "qa_radix", Holder.Radix.Select((m, i) => ((long)(i + 1), One("n", m))).ToList());
    }

    private sealed class PairTable : Migration
    {
        public override void Up(MigrationBuilder b)
        {
            var rows = new List<(long, string)>();
            long id = 0;
            foreach (var a in Holder.Extremes)
                foreach (var c in Holder.Extremes)
                    rows.Add((++id, JsonSerializer.Serialize(new Dictionary<string, string> { ["a"] = a, ["b"] = c })));
            Fill(b, "qa_pairs", rows);
        }
    }

    private sealed class NumPairTable : Migration
    {
        public override void Up(MigrationBuilder b)
        {
            var rows = new List<(long, string)>();
            long id = 0;
            foreach (var a in NumberTokens)
                foreach (var c in Holder.Extremes)
                    rows.Add((++id, "{\"a\": " + a + ", \"b\": " + JsonSerializer.Serialize(c) + "}"));
            Fill(b, "qa_numpairs", rows);
        }
    }

    private sealed class LongTable : Migration
    {
        public override void Up(MigrationBuilder b)
        {
            var rows = new List<(long, string)>();
            long id = 0;
            foreach (var a in Big)
                foreach (var c in Big.Concat(["7", "0", "-0", "1e131071"]))
                {
                    rows.Add((++id, JsonSerializer.Serialize(new Dictionary<string, string> { ["a"] = a, ["b"] = c })));
                    rows.Add((++id, JsonSerializer.Serialize(new Dictionary<string, string> { ["a"] = c, ["b"] = a })));
                }
            Fill(b, "qa_long", rows);
        }
    }

    private static ColumnValue Key(string k) => ColumnValue.JsonKeyValue("doc", new JsonKey(k), JsonValueOrder.Number);

    private static async Task<string> RowsAsync(OrmContext db, string table, ColumnPredicate predicate)
    {
        try
        {
            var select = new Select([new ColumnRef("id")], new TableRef(table), new Where(NodeList.Of([predicate.ToNode()])), new OrderBy([new OrderTerm(new ColumnRef("id"), false)]));
            return string.Join(",", await db.RowsAsync(select, r => r.GetInt64(0)));
        }
        catch (Exception e)
        {
            return "ERR:" + e.GetType().Name + ":" + e.Message[..Math.Min(100, e.Message.Length)];
        }
    }

    private static string Show(string s) => s.Length > 30 ? s[..14] + "...(" + s.Length + ")" : s;

    private async Task RunAsync(string name, Migration[] none, Func<OrmContext, OrmContext, Func<string, string, ColumnPredicate, Func<long, string>, Task>, Task> body, MigrationContribution table)
    {
        SqliteProviderFactory.Register();
        PostgresProviderFactory.Register();
        Holder.Boundary = Boundary();
        Holder.Extremes = Extremes();
        Holder.Radix = Radix();
        using var files = new SqliteFiles();
        await using var lite = await OrmLite.OpenAsync(new OrmLiteOptions { Provider = "sqlite", Path = files.Path("qa.db") });
        var server = PostgresServer.Require();
        await using (server)
        {
            var database = await server.CreateDatabaseAsync();
            await using var pg = await OrmLite.OpenAsync(new OrmLiteOptions { Provider = "postgres", ConnectionString = database, Pooling = false });
            var watch = Stopwatch.StartNew();
            await MigrationRunner.RunAsync(lite.DataSource, lite.Provider, [table]);
            output.WriteLine($"QAPROBE {name} sqlite migration {watch.Elapsed.TotalSeconds:F1}s");
            watch.Restart();
            await MigrationRunner.RunAsync(pg.DataSource, pg.Provider, [table]);
            output.WriteLine($"QAPROBE {name} postgres migration {watch.Elapsed.TotalSeconds:F1}s");
            watch.Restart();

            var report = new StringBuilder();
            var disagreements = 0;
            var queries = 0;
            async Task Same(string tbl, string pname, ColumnPredicate predicate, Func<long, string> label)
            {
                queries++;
                var a = await RowsAsync(lite, tbl, predicate);
                var b = await RowsAsync(pg, tbl, predicate);
                if (a == b) return;
                disagreements++;
                if (disagreements > 80) return;
                if (a.StartsWith("ERR", StringComparison.Ordinal) || b.StartsWith("ERR", StringComparison.Ordinal))
                {
                    report.AppendLine($"DISAGREE {tbl} {pname} sqlite={a[..Math.Min(120, a.Length)]} postgres={b[..Math.Min(120, b.Length)]}");
                    return;
                }
                var sa = a.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(long.Parse).ToHashSet();
                var sb = b.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(long.Parse).ToHashSet();
                report.AppendLine($"DISAGREE {tbl} {pname}: onlySqlite({sa.Except(sb).Count()})=[{string.Join(" | ", sa.Except(sb).Take(6).Select(label))}] onlyPostgres({sb.Except(sa).Count()})=[{string.Join(" | ", sb.Except(sa).Take(6).Select(label))}]");
            }

            await body(lite, pg, (t, n, p, l) => Same(t, n, p, l));
            output.WriteLine($"QAPROBE {name}: {queries} predicates, disagreements={disagreements}, {watch.Elapsed.TotalSeconds:F1}s");
            output.WriteLine(report.ToString());
            Assert.True(disagreements == 0, $"{name}: {disagreements} disagreements:\n{report}");
        }

        NpgsqlConnection.ClearAllPools();
    }

    private static readonly ColumnValue A2 = Key("a");
    private static readonly ColumnValue B2 = Key("b");
    private static readonly ColumnValue Ca = ColumnValue.Coalesce(A2, ColumnValue.Decimal(7m));

    [SkippableFact(DisplayName = "QA ORML-280 R3 boundary members of numeric, SQLite vs PostgreSQL")]
    public Task Boundary_members() => RunAsync("boundary", [], async (lite, pg, Same) =>
    {
        var boundary = Holder.Boundary;
        var n = Key("n");
        Func<long, string> label = id => Show(boundary[(int)id - 1]);
        await Same("qa_bound", "IsNull(n)", ColumnPredicate.IsNull(n), label);
        foreach (var d in new[] { 0m, 5m, -5m, 0.5m, 7m })
        {
            var lit = ColumnValue.Decimal(d);
            await Same("qa_bound", $"n<{d}", ColumnPredicate.Less(n, lit), label);
            await Same("qa_bound", $"n>{d}", ColumnPredicate.Greater(n, lit), label);
            await Same("qa_bound", $"n={d}", ColumnPredicate.Equal(n, lit), label);
            await Same("qa_bound", $"coalesce(n,7)={d}", ColumnPredicate.Equal(ColumnValue.Coalesce(n, ColumnValue.Decimal(7m)), lit), label);
        }
        await Same("qa_bound", "n in (0,5,-5)", ColumnPredicate.In(n, ColumnValue.Decimal(0m), ColumnValue.Decimal(5m), ColumnValue.Decimal(-5m)), label);
    }, MigrationContribution.For<BoundTable>("0001_qa_bound", Reversibility.Reversible, overridesDown: false));

    [SkippableFact(DisplayName = "QA ORML-280 R3 radix spellings at the digit limit, SQLite vs PostgreSQL")]
    public Task Radix_members() => RunAsync("radix", [], async (lite, pg, Same) =>
    {
        var radix = Holder.Radix;
        var n = Key("n");
        Func<long, string> label = id => Show(radix[(int)id - 1]) + " #" + id;
        await Same("qa_radix", "IsNull(n)", ColumnPredicate.IsNull(n), label);
        await Same("qa_radix", "n>5", ColumnPredicate.Greater(n, ColumnValue.Decimal(5m)), label);
        await Same("qa_radix", "n<5", ColumnPredicate.Less(n, ColumnValue.Decimal(5m)), label);
    }, MigrationContribution.For<RadixTable>("0001_qa_radix", Reversibility.Reversible, overridesDown: false));

    [SkippableFact(DisplayName = "QA ORML-280 R3 every ordered pair of extreme members, SQLite vs PostgreSQL")]
    public Task Pairs_of_extremes() => RunAsync("pairs", [], async (lite, pg, Same) =>
    {
        var extremes = Holder.Extremes;
        Func<long, string> label = id => $"a={Show(extremes[(int)((id - 1) / extremes.Count)])} b={Show(extremes[(int)((id - 1) % extremes.Count)])}";
        await Same("qa_pairs", "coalesce(a,7) < b", ColumnPredicate.Less(Ca, B2), label);
        await Same("qa_pairs", "coalesce(a,7) > b", ColumnPredicate.Greater(Ca, B2), label);
        await Same("qa_pairs", "coalesce(a,7) = b", ColumnPredicate.Equal(Ca, B2), label);
        await Same("qa_pairs", "coalesce(a,7) <= coalesce(b,9)", ColumnPredicate.LessOrEqual(Ca, ColumnValue.Coalesce(B2, ColumnValue.Decimal(9m))), label);
        await Same("qa_pairs", "in(coalesce(a,7), b, 5)", ColumnPredicate.In(Ca, B2, ColumnValue.Integer(5)), label);
        await Same("qa_pairs", "coalesce(a,7) <> coalesce(b,0)", ColumnPredicate.NotEqual(Ca, ColumnValue.Coalesce(B2, ColumnValue.Decimal(0m))), label);
    }, MigrationContribution.For<PairTable>("0001_qa_pairs", Reversibility.Reversible, overridesDown: false));

    [SkippableFact(DisplayName = "QA ORML-280 R3 JSON number tokens against extreme members, SQLite vs PostgreSQL")]
    public Task Number_tokens_against_extremes() => RunAsync("numpairs", [], async (lite, pg, Same) =>
    {
        var extremes = Holder.Extremes;
        Func<long, string> label = id => $"a={NumberTokens[(int)((id - 1) / extremes.Count)]} b={Show(extremes[(int)((id - 1) % extremes.Count)])}";
        await Same("qa_numpairs", "coalesce(a,7) < b", ColumnPredicate.Less(Ca, B2), label);
        await Same("qa_numpairs", "coalesce(a,7) > b", ColumnPredicate.Greater(Ca, B2), label);
        await Same("qa_numpairs", "coalesce(a,7) = b", ColumnPredicate.Equal(Ca, B2), label);
    }, MigrationContribution.For<NumPairTable>("0001_qa_numpairs", Reversibility.Reversible, overridesDown: false));

    [SkippableFact(DisplayName = "QA ORML-280 R3 members of 131072 digits, SQLite vs PostgreSQL")]
    public Task Long_members() => RunAsync("long", [], async (lite, pg, Same) =>
    {
        await Same("qa_long", "coalesce(a,7) < b", ColumnPredicate.Less(Ca, B2), id => $"row {id}");
        await Same("qa_long", "coalesce(a,7) > b", ColumnPredicate.Greater(Ca, B2), id => $"row {id}");
        await Same("qa_long", "coalesce(a,7) = b", ColumnPredicate.Equal(Ca, B2), id => $"row {id}");
    }, MigrationContribution.For<LongTable>("0001_qa_long", Reversibility.Reversible, overridesDown: false));

    private static class Holder
    {
        internal static List<string> Boundary = [];
        internal static List<string> Extremes = [];
        internal static List<string> Radix = [];
    }
}
