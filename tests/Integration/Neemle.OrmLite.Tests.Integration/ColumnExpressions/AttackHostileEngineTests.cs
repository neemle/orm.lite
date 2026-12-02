// Provenance (section 803.8): ORML-280, FULL, round 1. Attempts written by the lane that runs the pass (not reviewer-authored).
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Npgsql;

namespace Neemle.OrmLite.Tests.Integration.ColumnExpressions;

// Attack: text, names and JSON keys that carry syntax of either engine, or of a client library, stay data on both engines; and a
// very long list of decimal items is one statement both engines answer the same way.
public sealed class AttackHostileEngineTests
{
    private static readonly string[] Texts =
    [
        "{0}", "{", "}", "@p0", "@", ":x", "::text", "$1", "$$", "$a$ x $a$", "?", "??", "\\", "\\'", "'", "''", "'' OR 1=1 --",
        "\"", "\"\"", "%", "_", "%s", "--", "/*", "*/ DROP", ";", "; DROP TABLE atk_h; --", "\u2028", "\u0085", "a\nb", "a\rb",
        "a\tb", "\U0001F600", "x\u202ey", "é", "e\u0301", "İ", "ß", "\ufeff", "\uffff", "\u0001", "E'\\x41'",
        "U&'\\0041'", "N'x'", "0x41", "NULL", "null", "true", "1e5", " ", "  trailing  ", "", "a\\", "\\\\", "[x]", "`x`",
    ];

    private sealed class Hostile : Migration
    {
        public override void Up(MigrationBuilder b)
        {
            b.CreateTable("atk_h", t => t.Column("id", ColumnType.Int64, false, true).Column("name", ColumnType.Text).JsonbColumn("doc"));
            for (var i = 0; i < Texts.Length; i++)
                b.InsertData("atk_h", ["id", "name", "doc"], [(long)(i + 1), Texts[i], JsonSerializer.Serialize(new Dictionary<string, string> { [Texts[i]] = "v" })]);
        }
    }

    private static readonly MigrationContribution Table = MigrationContribution.For<Hostile>("0001_atk_h", Reversibility.Reversible, overridesDown: false);

    private static async Task<string> RowsAsync(OrmContext db, ColumnPredicate predicate)
    {
        try
        {
            var select = new Select(
                [new ColumnRef("id")],
                new TableRef("atk_h"),
                new Where(NodeList.Of([predicate.ToNode()])),
                new OrderBy([new OrderTerm(new ColumnRef("id"), false)]));
            return string.Join(",", await db.RowsAsync(select, r => r.GetInt64(0)));
        }
        catch (Exception e)
        {
            return "ERR:" + e.GetType().Name + ":" + e.Message[..Math.Min(100, e.Message.Length)];
        }
    }

    [SkippableFact(DisplayName = "ATTACK E3 hostile text, names and keys stay data on SQLite and PostgreSQL, and a 30000-item decimal list is answered alike")]
    public async Task Hostile_text_stays_data_on_both_engines()
    {
        SqliteProviderFactory.Register();
        PostgresProviderFactory.Register();
        using var files = new SqliteFiles();
        await using var lite = await OrmLite.OpenAsync(new OrmLiteOptions { Provider = "sqlite", Path = files.Path("atk3.db") });
        var server = PostgresServer.Require();
        await using (server)
        {
            var database = await server.CreateDatabaseAsync();
            await using var pg = await OrmLite.OpenAsync(new OrmLiteOptions { Provider = "postgres", ConnectionString = database, Pooling = false });
            await MigrationRunner.RunAsync(lite.DataSource, lite.Provider, [Table]);
            await MigrationRunner.RunAsync(pg.DataSource, pg.Provider, [Table]);

            var report = new StringBuilder();
            async Task Expect(string name, ColumnPredicate predicate, string expected)
            {
                foreach (var (engine, db) in new[] { ("sqlite", lite), ("postgres", pg) })
                {
                    var actual = await RowsAsync(db, predicate);
                    if (actual != expected) report.Append("FAIL ").Append(engine).Append(' ').Append(name).Append(" expected [").Append(expected).Append("] got [").Append(actual).Append(']').AppendLine();
                }
            }

            for (var i = 0; i < Texts.Length; i++)
            {
                var t = Texts[i];
                var id = (i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);
                var label = i + ":" + t.Replace("\n", "\\n", StringComparison.Ordinal).Replace("\r", "\\r", StringComparison.Ordinal);
                await Expect("name = " + label, ColumnPredicate.Equal(ColumnValue.Column("name"), ColumnValue.Text(t)), id);
                await Expect("in " + label, ColumnPredicate.In(ColumnValue.Column("name"), ColumnValue.Text(t), ColumnValue.Text("zzz")), id);
                await Expect("key " + label, ColumnPredicate.Equal(ColumnValue.JsonKeyValue("doc", new JsonKey(t)), ColumnValue.Text("v")), string.Join(",", Enumerable.Range(1, Texts.Length).Where(j => Texts[j - 1] == t)));
                await Expect("length " + label, ColumnPredicate.And(ColumnPredicate.Equal(ColumnValue.Column("name"), ColumnValue.Text(t)), ColumnPredicate.Equal(ColumnValue.Length(ColumnValue.Column("name")), ColumnValue.Integer(t.EnumerateRunes().Count()))), id);
            }

            var items = new ColumnValue[30_000];
            for (var i = 0; i < items.Length; i++) items[i] = ColumnValue.Decimal(i + 1);
            var all = string.Join(",", Enumerable.Range(1, Texts.Length));
            var watch = Stopwatch.StartNew();
            await Expect("30000 decimal items", ColumnPredicate.In(ColumnValue.Column("id"), items), all);
            watch.Stop();
            Assert.True(report.Length == 0, report.ToString());
            Assert.True(watch.ElapsedMilliseconds < 20_000, $"the long list took {watch.ElapsedMilliseconds} ms on both engines");
        }

        NpgsqlConnection.ClearAllPools();
    }
}
