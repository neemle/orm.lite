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
        // radix, boundary at 10^131072
        var below = (BigInteger.Pow(10, 131072) - 1).ToString("x", CultureInfo.InvariantCulture).TrimStart('0');
        var at = BigInteger.Pow(10, 131072).ToString("x", CultureInfo.InvariantCulture).TrimStart('0');
        list.AddRange(["0x" + below, "-0x" + below, "0x" + at, "0x" + Z(300000) + "1f", "0x" + new string('f', 110000), "0o" + new string('7', 100000), "0o" + new string('7', 150000), "0b" + new string('1', 435411), "0b" + new string('1', 435412), "0b" + new string('1', 435413), "0b1" + Z(435411), "0b1" + Z(435412)]);
        return list;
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

    private sealed class Tables : Migration
    {
        public override void Up(MigrationBuilder b)
        {
            var boundary = Holder.Boundary;
            var extremes = Holder.Extremes;
            b.CreateTable("qa_bound", t => t.Column("id", ColumnType.Int64, false, true).JsonbColumn("doc"));
            for (var i = 0; i < boundary.Count; i++)
                b.InsertData("qa_bound", ["id", "doc"], [(long)(i + 1), JsonSerializer.Serialize(new Dictionary<string, string> { ["n"] = boundary[i] })]);
            b.CreateTable("qa_pairs", t => t.Column("id", ColumnType.Int64, false, true).JsonbColumn("doc"));
            long id = 0;
            foreach (var a in extremes)
                foreach (var c in extremes)
                    b.InsertData("qa_pairs", ["id", "doc"], [++id, JsonSerializer.Serialize(new Dictionary<string, string> { ["a"] = a, ["b"] = c })]);
            b.CreateTable("qa_numpairs", t => t.Column("id", ColumnType.Int64, false, true).JsonbColumn("doc"));
            id = 0;
            foreach (var a in NumberTokens)
                foreach (var c in extremes)
                    b.InsertData("qa_numpairs", ["id", "doc"], [++id, "{\"a\": " + a + ", \"b\": " + JsonSerializer.Serialize(c) + "}"]);
            b.CreateTable("qa_long", t => t.Column("id", ColumnType.Int64, false, true).JsonbColumn("doc"));
            id = 0;
            foreach (var a in Big)
                foreach (var c in Big.Concat(["7", "0", "-0", "1e131071"]))
                {
                    b.InsertData("qa_long", ["id", "doc"], [++id, JsonSerializer.Serialize(new Dictionary<string, string> { ["a"] = a, ["b"] = c })]);
                    b.InsertData("qa_long", ["id", "doc"], [++id, JsonSerializer.Serialize(new Dictionary<string, string> { ["a"] = c, ["b"] = a })]);
                }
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

    [SkippableFact(DisplayName = "QA ORML-280 R3 parity probe: limits of numeric, pairs of extremes, SQLite vs PostgreSQL")]
    public async Task Parity()
    {
        SqliteProviderFactory.Register();
        PostgresProviderFactory.Register();
        var boundary = Boundary();
        var extremes = Extremes();
        var migration = MigrationContribution.For<Tables>("0001_qa_numeric", Reversibility.Reversible, overridesDown: false);
        // The migration needs its inputs: they are read from a static holder so the generic registration stays parameterless.
        Holder.Boundary = boundary;
        Holder.Extremes = extremes;
        using var files = new SqliteFiles();
        await using var lite = await OrmLite.OpenAsync(new OrmLiteOptions { Provider = "sqlite", Path = files.Path("qa.db") });
        var server = PostgresServer.Require();
        await using (server)
        {
            var database = await server.CreateDatabaseAsync();
            await using var pg = await OrmLite.OpenAsync(new OrmLiteOptions { Provider = "postgres", ConnectionString = database, Pooling = false });
            var watch = Stopwatch.StartNew();
            await MigrationRunner.RunAsync(lite.DataSource, lite.Provider, [migration]);
            output.WriteLine($"QAPROBE sqlite migration {watch.Elapsed.TotalSeconds:F1}s");
            watch.Restart();
            await MigrationRunner.RunAsync(pg.DataSource, pg.Provider, [migration]);
            output.WriteLine($"QAPROBE postgres migration {watch.Elapsed.TotalSeconds:F1}s");

            var report = new StringBuilder();
            var disagreements = 0;
            var queries = 0;
            async Task Same(string table, string name, ColumnPredicate predicate, Func<long, string> label)
            {
                queries++;
                var a = await RowsAsync(lite, table, predicate);
                var b = await RowsAsync(pg, table, predicate);
                if (a == b) return;
                disagreements++;
                if (disagreements > 80) return;
                if (a.StartsWith("ERR", StringComparison.Ordinal) || b.StartsWith("ERR", StringComparison.Ordinal))
                {
                    report.AppendLine($"DISAGREE {table} {name} sqlite={a[..Math.Min(120, a.Length)]} postgres={b[..Math.Min(120, b.Length)]}");
                    return;
                }
                var sa = a.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(long.Parse).ToHashSet();
                var sb = b.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(long.Parse).ToHashSet();
                var onlyLite = sa.Except(sb).Take(6).Select(label);
                var onlyPg = sb.Except(sa).Take(6).Select(label);
                report.AppendLine($"DISAGREE {table} {name}: onlySqlite({sa.Except(sb).Count()})=[{string.Join(" | ", onlyLite)}] onlyPostgres({sb.Except(sa).Count()})=[{string.Join(" | ", onlyPg)}]");
            }

            var n = Key("n");
            Func<long, string> boundLabel = id => Show(boundary[(int)id - 1]);
            await Same("qa_bound", "IsNull(n)", ColumnPredicate.IsNull(n), boundLabel);
            foreach (var d in new[] { 0m, 5m, -5m, 0.5m, 7m })
            {
                var lit = ColumnValue.Decimal(d);
                await Same("qa_bound", $"n<{d}", ColumnPredicate.Less(n, lit), boundLabel);
                await Same("qa_bound", $"n>{d}", ColumnPredicate.Greater(n, lit), boundLabel);
                await Same("qa_bound", $"n={d}", ColumnPredicate.Equal(n, lit), boundLabel);
                await Same("qa_bound", $"coalesce(n,7)={d}", ColumnPredicate.Equal(ColumnValue.Coalesce(n, ColumnValue.Decimal(7m)), lit), boundLabel);
            }
            await Same("qa_bound", "n in (0,5,-5)", ColumnPredicate.In(n, ColumnValue.Decimal(0m), ColumnValue.Decimal(5m), ColumnValue.Decimal(-5m)), boundLabel);

            var a2 = Key("a");
            var b2 = Key("b");
            Func<long, string> pairLabel = id => $"a={Show(extremes[(int)((id - 1) / extremes.Count)])} b={Show(extremes[(int)((id - 1) % extremes.Count)])}";
            var ca = ColumnValue.Coalesce(a2, ColumnValue.Decimal(7m));
            await Same("qa_pairs", "coalesce(a,7) < b", ColumnPredicate.Less(ca, b2), pairLabel);
            await Same("qa_pairs", "coalesce(a,7) > b", ColumnPredicate.Greater(ca, b2), pairLabel);
            await Same("qa_pairs", "coalesce(a,7) = b", ColumnPredicate.Equal(ca, b2), pairLabel);
            await Same("qa_pairs", "coalesce(a,7) <= coalesce(b,9)", ColumnPredicate.LessOrEqual(ca, ColumnValue.Coalesce(b2, ColumnValue.Decimal(9m))), pairLabel);
            await Same("qa_pairs", "in(coalesce(a,7), b, 5)", ColumnPredicate.In(ca, b2, ColumnValue.Integer(5)), pairLabel);
            await Same("qa_pairs", "a <> b (decimal side)", ColumnPredicate.NotEqual(ca, ColumnValue.Coalesce(b2, ColumnValue.Decimal(0m))), pairLabel);

            Func<long, string> numLabel = id => $"a={NumberTokens[(int)((id - 1) / extremes.Count)]} b={Show(extremes[(int)((id - 1) % extremes.Count)])}";
            await Same("qa_numpairs", "coalesce(a,7) < b", ColumnPredicate.Less(ca, b2), numLabel);
            await Same("qa_numpairs", "coalesce(a,7) > b", ColumnPredicate.Greater(ca, b2), numLabel);
            await Same("qa_numpairs", "coalesce(a,7) = b", ColumnPredicate.Equal(ca, b2), numLabel);

            Func<long, string> longLabel = id => $"row {id}";
            await Same("qa_long", "coalesce(a,7) < b", ColumnPredicate.Less(ca, b2), longLabel);
            await Same("qa_long", "coalesce(a,7) > b", ColumnPredicate.Greater(ca, b2), longLabel);
            await Same("qa_long", "coalesce(a,7) = b", ColumnPredicate.Equal(ca, b2), longLabel);

            output.WriteLine($"QAPROBE parity: {queries} predicates, {boundary.Count} boundary members, {extremes.Count * extremes.Count} pairs, disagreements={disagreements}");
            output.WriteLine(report.ToString());
            Assert.True(disagreements == 0, $"{disagreements} disagreements:\n{report}");
        }

        NpgsqlConnection.ClearAllPools();
    }

    private static class Holder
    {
        internal static List<string> Boundary = [];
        internal static List<string> Extremes = [];
    }
}
