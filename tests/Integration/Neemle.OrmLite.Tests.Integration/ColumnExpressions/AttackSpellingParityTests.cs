// Provenance (section 803.8): ORML-280, FULL, round 1. Attempts written by the lane that runs the pass (not reviewer-authored).
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Npgsql;

namespace Neemle.OrmLite.Tests.Integration.ColumnExpressions;

// Attack: a JSON string member that PostgreSQL reads as a number, in every spelling, read in Number order and compared with a
// decimal literal, must select the same rows on SQLite as on PostgreSQL (the contract the builder states for number operands).
public sealed class AttackSpellingParityTests
{
    private static readonly string[] Members =
    [
        "1e20000", "1e100000", "1e131071", "1e131072", "1e-20000", "1e-100000", "1e-1073741822", "0e1073741822", "0e-1073741822",
        "1e1073741822", "1e1073741823", "0.5e10001", "-1e20000", "-1e-20000", "1e10000", "1e10001", "1e-10000", "1e-10001",
        "1e+5", "1E5", "1e5.5", "1 e5", "1e 5", "1e1_0", "1_000.0_1", ".5", "5.", "-.5e1", "+12", "-0", "0e0", "-0.0",
        " \u00a012", "\u200312", "\uff11\uff12", "\u0661\u0662", "\t\n12\v\f\r ", "12\u00a0", "0x1F", "0X1f", "0x_1F", "0x1F_",
        "0x1__F", "0b2", "0b1_0", "0o17", "0o8", "-0x10", "+0b11", "0xFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFF",
        "NaN", "nan ", "Infinity", "-Infinity", "inf", "1,000", "$12", "12%", "", " ", "12 34", "--12", "+-12", "1e", "e5",
        new string('0', 200_000) + "1", "-" + new string('0', 140_000) + "7", "1" + new string('0', 131_071), new string('9', 140_000),
        "0." + new string('0', 20_000) + "1", "0." + new string('0', 16_383) + "1", "1." + new string('0', 30_000),
        "0x" + new string('f', 110_000),
    ];

    private static readonly decimal[] Literals = [0m, 5m, -5m, 0.5m, 7m];

    private sealed class Spellings : Migration
    {
        public override void Up(MigrationBuilder b)
        {
            b.CreateTable("atk_sp", t => t.Column("id", ColumnType.Int64, false, true).JsonbColumn("doc"));
            for (var i = 0; i < Members.Length; i++)
                b.InsertData("atk_sp", ["id", "doc"], [(long)(i + 1), JsonSerializer.Serialize(new Dictionary<string, string> { ["n"] = Members[i] })]);
            // True JSON numbers at the edges of what a number can hold.
            b.InsertData("atk_sp", ["id", "doc"], [1001L, "{\"n\": 1e20000}"]);
            b.InsertData("atk_sp", ["id", "doc"], [1002L, "{\"n\": 1e-5000}"]);
            b.InsertData("atk_sp", ["id", "doc"], [1003L, "{\"n\": 1e100000}"]);
        }
    }

    private static readonly MigrationContribution Table = MigrationContribution.For<Spellings>("0001_atk_sp", Reversibility.Reversible, overridesDown: false);

    private static ColumnValue N() => ColumnValue.JsonKeyValue("doc", new JsonKey("n"), JsonValueOrder.Number);

    private static async Task<string> RowsAsync(OrmContext db, ColumnPredicate predicate)
    {
        try
        {
            var select = new Select(
                [new ColumnRef("id")],
                new TableRef("atk_sp"),
                new Where(NodeList.Of([predicate.ToNode()])),
                new OrderBy([new OrderTerm(new ColumnRef("id"), false)]));
            return string.Join(",", await db.RowsAsync(select, r => r.GetInt64(0)));
        }
        catch (Exception e)
        {
            return "ERR:" + e.GetType().Name + ":" + e.Message[..Math.Min(80, e.Message.Length)];
        }
    }

    [SkippableFact(DisplayName = "ATTACK E1 a string member read as a number selects the same rows on SQLite and PostgreSQL, whatever its spelling")]
    public async Task Spellings_select_the_same_rows_on_both_engines()
    {
        SqliteProviderFactory.Register();
        PostgresProviderFactory.Register();
        using var files = new SqliteFiles();
        await using var lite = await OrmLite.OpenAsync(new OrmLiteOptions { Provider = "sqlite", Path = files.Path("atk.db") });
        var server = PostgresServer.Require();
        await using (server)
        {
            var database = await server.CreateDatabaseAsync();
            await using var pg = await OrmLite.OpenAsync(new OrmLiteOptions { Provider = "postgres", ConnectionString = database, Pooling = false });
            await MigrationRunner.RunAsync(lite.DataSource, lite.Provider, [Table]);
            await MigrationRunner.RunAsync(pg.DataSource, pg.Provider, [Table]);

            var report = new StringBuilder();
            var disagreements = 0;
            async Task Same(string name, ColumnPredicate predicate)
            {
                var a = await RowsAsync(lite, predicate);
                var b = await RowsAsync(pg, predicate);
                if (a == b) return;
                disagreements++;
                var onlyLite = a.StartsWith("ERR", StringComparison.Ordinal) || b.StartsWith("ERR", StringComparison.Ordinal)
                    ? ""
                    : " onlySqlite=[" + string.Join(",", a.Split(',', StringSplitOptions.RemoveEmptyEntries).Except(b.Split(',', StringSplitOptions.RemoveEmptyEntries))) + "] onlyPostgres=[" + string.Join(",", b.Split(',', StringSplitOptions.RemoveEmptyEntries).Except(a.Split(',', StringSplitOptions.RemoveEmptyEntries))) + "]";
                report.Append("DISAGREE ").Append(name).Append(onlyLite).Append(a.StartsWith("ERR", StringComparison.Ordinal) || b.StartsWith("ERR", StringComparison.Ordinal) ? " sqlite=" + a + " postgres=" + b : "").AppendLine();
            }

            await Same("IsNull(N)", ColumnPredicate.IsNull(N()));
            foreach (var d in Literals)
            {
                var lit = ColumnValue.Decimal(d);
                await Same($"N < {d}", ColumnPredicate.Less(N(), lit));
                await Same($"N > {d}", ColumnPredicate.Greater(N(), lit));
                await Same($"N = {d}", ColumnPredicate.Equal(N(), lit));
                await Same($"coalesce(N, 7) = {d}", ColumnPredicate.Equal(ColumnValue.Coalesce(N(), ColumnValue.Decimal(7m)), lit));
            }

            var members = string.Join(" | ", Members.Select((m, i) => (i + 1) + "=" + (m.Length > 24 ? m[..12] + "...(" + m.Length + ")" : m.Replace("\n", "\\n", StringComparison.Ordinal))));
            Assert.True(disagreements == 0, "SQLite and PostgreSQL select different rows for these predicates (row id = 1-based index; 1001..1003 are JSON numbers):\n" + report + "\nmembers: " + members);
        }

        NpgsqlConnection.ClearAllPools();
    }
}

public sealed class AttackDecimalCostTests
{
    private sealed class Hex : Migration
    {
        public override void Up(MigrationBuilder b) => b
            .CreateTable("atk_hex", t => t.Column("id", ColumnType.Int64, false, true).JsonbColumn("doc"))
            .InsertData("atk_hex", ["id", "doc"],
                [1L, "{\"n\": \"0x" + new string('f', 60_000) + "\"}"],
                [2L, "{\"n\": \"5\"}"]);
    }

    private static readonly MigrationContribution Table = MigrationContribution.For<Hex>("0001_atk_hex", Reversibility.Reversible, overridesDown: false);

    [Fact(DisplayName = "ATTACK E2 one statement over a row whose member is a 60000-digit hexadecimal string finishes in bounded time on SQLite")]
    public async Task A_long_hex_member_does_not_stall_one_statement()
    {
        SqliteProviderFactory.Register();
        using var files = new SqliteFiles();
        await using var db = await OrmLite.OpenAsync(new OrmLiteOptions { Provider = "sqlite", Path = files.Path("atk2.db") });
        await MigrationRunner.RunAsync(db.DataSource, db.Provider, [Table]);
        var predicate = ColumnPredicate.Greater(ColumnValue.JsonKeyValue("doc", new JsonKey("n"), JsonValueOrder.Number), ColumnValue.Decimal(5m));
        var select = new Select([new ColumnRef("id")], new TableRef("atk_hex"), new Where(NodeList.Of([predicate.ToNode()])));
        var watch = Stopwatch.StartNew();
        var rows = (await db.RowsAsync(select, r => r.GetInt64(0))).ToArray();
        watch.Stop();
        Assert.Equal([1L], rows);
        Assert.True(watch.ElapsedMilliseconds < 500, $"one select over a 60000-digit hexadecimal member took {watch.ElapsedMilliseconds} ms");
    }
}
