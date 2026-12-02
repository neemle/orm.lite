// Provenance (section 803.8): ORML-280, FULL, round 2 (fix-verification pass on head 3b99bf3b). Attempts written by the lane that runs the pass (not reviewer-authored).
using System.Globalization;
using System.Numerics;
using System.Text;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Npgsql;

namespace Neemle.OrmLite.Tests.Integration.ColumnExpressions;

// Attacks on the shapes round 1 left: JSON members written as true JSON numbers in every notation, a decimal column ordered, indexed and
// made unique, and the exact sum of decimals, each on SQLite and on PostgreSQL with the same expected rows.
public sealed class AttackR4EngineShapesTests
{
    private static string Zeros(int count) => new('0', count);

    private static readonly List<string> NumberTokens = BuildNumberTokens();

    private static List<string> BuildNumberTokens()
    {
        var all = new HashSet<string>(StringComparer.Ordinal)
        {
            "0", "-0", "1", "-1", "9007199254740993", "-9007199254740993", "9223372036854775807", "9223372036854775808", "-9223372036854775808", "-9223372036854775809",
            "18446744073709551615", "18446744073709551616", "12345678901234567890123456789", "79228162514264337593543950335", "79228162514264337593543950336",
            "-79228162514264337593543950335", "0.1", "0.10000000000000000555", "1.0", "1.00", "0.5", "5.00000000000000000000000000001", "-0.0", "0.0000001", "123.456",
            "1e2", "1E2", "1e+2", "1e-2", "1.5e3", "15e2", "1e0", "-1e-7", "0.1e1", "10e-1", "1e400", "1e-400", "1e308", "1e309", "1e-324", "1e-325", "2.5e-324",
            "1.7976931348623157e308", "1.7976931348623159e308", "4.9e-324", "1e5000", "1e-5000", "1e131071", "1e-16383", "0e0", "0.0e5", "0e-5000", "-1e20000", "5e0", "50e-1", "0.05e2",
            "7", "7.0", "70e-1", "0.7e1", "-5", "-5.0", "-50e-1", "0.5e0", "5e-1", "0.05e1",
        };
        foreach (var whole in new[] { "1", "12", "123456789012345678901234567" })
            foreach (var fraction in new[] { string.Empty, ".5", ".25", ".000000000000000000000000001" })
                foreach (var exponent in new[] { string.Empty, "e0", "e5", "e-5", "e20", "e-20", "e27", "e-27", "E+3", "e400", "e-400", "e5000", "e-5000" })
                    foreach (var sign in new[] { string.Empty, "-" })
                        all.Add(sign + whole + fraction + exponent);
        for (var k = 14; k <= 40; k++) all.Add("1" + Zeros(k));
        for (var k = 14; k <= 40; k++) all.Add("-1" + Zeros(k) + ".5");
        return all.ToList();
    }

    private sealed class Numbers : Migration
    {
        public override void Up(MigrationBuilder b)
        {
            b.CreateTable("atk4_num", t => t.Column("id", ColumnType.Int64, false, true).JsonbColumn("doc"));
            b.InsertData(
                "atk4_num",
                ["id", "doc"],
                NumberTokens.Select((token, i) => new object?[] { (long)(i + 1), "{\"n\": " + token + "}" }).ToArray());
        }
    }

    private static readonly MigrationContribution NumberTable = MigrationContribution.For<Numbers>("0001_atk4_num", Reversibility.Reversible, overridesDown: false);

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

    private static async Task<(OrmContext Lite, OrmContext Pg, PostgresServer Server, SqliteFiles Files)> OpenBothAsync()
    {
        SqliteProviderFactory.Register();
        PostgresProviderFactory.Register();
        var files = new SqliteFiles();
        var lite = await OrmLite.OpenAsync(new OrmLiteOptions { Provider = "sqlite", Path = files.Path("atk4b.db") });
        var server = PostgresServer.Require();
        var database = await server.CreateDatabaseAsync();
        var pg = await OrmLite.OpenAsync(new OrmLiteOptions { Provider = "postgres", ConnectionString = database, Pooling = false });
        return (lite, pg, server, files);
    }

    [SkippableFact(DisplayName = "ATTACK R4-E2 a member written as a JSON number in any notation selects the same rows on SQLite and PostgreSQL")]
    public async Task Json_numbers_select_the_same_rows_on_both_engines()
    {
        var (lite, pg, server, files) = await OpenBothAsync();
        using (files)
        await using (server)
        await using (lite)
        await using (pg)
        {
            await MigrationRunner.RunAsync(lite.DataSource, lite.Provider, [NumberTable]);
            await MigrationRunner.RunAsync(pg.DataSource, pg.Provider, [NumberTable]);
            var report = new StringBuilder();
            var disagreements = 0;
            async Task Same(string name, ColumnPredicate predicate)
            {
                var a = await RowsAsync(lite, "atk4_num", predicate);
                var b = await RowsAsync(pg, "atk4_num", predicate);
                if (a.SetEquals(b)) return;
                var onlyLite = a.Except(b).OrderBy(x => x).ToList();
                var onlyPg = b.Except(a).OrderBy(x => x).ToList();
                disagreements += onlyLite.Count + onlyPg.Count;
                report.Append("DISAGREE ").Append(name).Append(": sqlite-only ").Append(onlyLite.Count).Append(", postgres-only ").Append(onlyPg.Count).AppendLine();
                foreach (var id in onlyLite.Take(20)) report.Append("   sqlite-only   ").AppendLine(NumberTokens[(int)id - 1]);
                foreach (var id in onlyPg.Take(20)) report.Append("   postgres-only ").AppendLine(NumberTokens[(int)id - 1]);
            }

            await Same("IsNull(N)", ColumnPredicate.IsNull(N()));
            foreach (var d in new[] { 0m, 5m, -5m, 0.5m, 7m, 1m, 0.1m, decimal.MaxValue, decimal.MinValue, 0.0000000000000000000000000001m, 1234567890123456789012345678m, 9007199254740993m })
            {
                var lit = ColumnValue.Decimal(d);
                await Same($"N < {d}", ColumnPredicate.Less(N(), lit));
                await Same($"N > {d}", ColumnPredicate.Greater(N(), lit));
                await Same($"N = {d}", ColumnPredicate.Equal(N(), lit));
                await Same($"N <> {d}", ColumnPredicate.NotEqual(N(), lit));
                await Same($"In(N, {d}, 7)", ColumnPredicate.In(N(), lit, ColumnValue.Decimal(7m)));
                await Same($"coalesce(N, 7) <= {d}", ColumnPredicate.LessOrEqual(ColumnValue.Coalesce(N(), ColumnValue.Decimal(7m)), lit));
            }

            Assert.True(disagreements == 0, $"SQLite and PostgreSQL select different rows ({NumberTokens.Count} JSON numbers, row id = 1-based index):\n" + report);
        }

        NpgsqlConnection.ClearAllPools();
    }

    private static List<decimal> DecimalValues()
    {
        var random = new Random(8034);
        var list = new List<decimal>();
        for (var i = 0; i < 400; i++)
        {
            var whole = random.Next(0, 19);
            var fraction = random.Next(0, 11);
            var digits = new StringBuilder();
            for (var w = 0; w < whole; w++) digits.Append((char)('0' + random.Next(10)));
            if (whole == 0) digits.Append('0');
            if (fraction > 0)
            {
                digits.Append('.');
                for (var f = 0; f < fraction; f++) digits.Append((char)('0' + random.Next(10)));
            }
            var value = decimal.Parse(digits.ToString(), CultureInfo.InvariantCulture);
            list.Add(random.Next(2) == 0 ? value : -value);
        }
        list.AddRange([0m, -0m, 0.0m, 1m, 1.0m, 1.00m, -1.0m, 999999999999999999.9999999999m, -999999999999999999.9999999999m, 0.0000000001m, -0.0000000001m]);
        return list;
    }

    private static void BuildOrdered(MigrationBuilder b, string table, bool indexed)
    {
        var values = DecimalValues();
        b.CreateTable(table, t => t.Column("id", ColumnType.Int64, false, true).DecimalColumn("v", 28, 10));
        if (indexed) b.CreateIndex("ix_" + table, table, "v");
        b.InsertData(table, ["id", "v"], values.Select((v, i) => new object?[] { (long)(i + 1), v }).ToArray());
    }

    private sealed class PlainOrdered : Migration
    {
        public override void Up(MigrationBuilder b) => BuildOrdered(b, "atk4_dec_plain", false);
    }

    private sealed class IndexedOrdered : Migration
    {
        public override void Up(MigrationBuilder b) => BuildOrdered(b, "atk4_dec_ix", true);
    }

    [SkippableFact(DisplayName = "ATTACK R4-E3 a decimal column ordered with and without an index is in the exact numeric order on SQLite and on PostgreSQL")]
    public async Task A_decimal_column_orders_by_value_with_and_without_an_index()
    {
        var (lite, pg, server, files) = await OpenBothAsync();
        using (files)
        await using (server)
        await using (lite)
        await using (pg)
        {
            var values = DecimalValues();
            var failures = new List<string>();
            MigrationContribution[] contributions =
            [
                MigrationContribution.For<PlainOrdered>("0001_atk4_dec_plain", Reversibility.Reversible, overridesDown: false),
                MigrationContribution.For<IndexedOrdered>("0002_atk4_dec_ix", Reversibility.Reversible, overridesDown: false),
            ];
            foreach (var (name, db) in new[] { ("sqlite", lite), ("postgres", pg) })
            {
                await MigrationRunner.RunAsync(db.DataSource, db.Provider, contributions);
                foreach (var table in new[] { "atk4_dec_plain", "atk4_dec_ix" })
                    foreach (var descending in new[] { false, true })
                    {
                        var expected = (descending
                            ? Enumerable.Range(0, values.Count).OrderByDescending(i => values[i]).ThenBy(i => i)
                            : Enumerable.Range(0, values.Count).OrderBy(i => values[i]).ThenBy(i => i)).Select(i => (long)(i + 1)).ToList();
                        var select = new Select(
                            [new ColumnRef("id")],
                            new TableRef(table),
                            null,
                            new OrderBy([new OrderTerm(new ColumnRef("v"), descending), new OrderTerm(new ColumnRef("id"), false)]));
                        var rows = await db.RowsAsync(select, r => r.GetInt64(0));
                        if (rows.SequenceEqual(expected)) continue;
                        var at = Enumerable.Range(0, Math.Min(rows.Count, expected.Count)).First(i => rows[i] != expected[i]);
                        failures.Add($"{name} {table} descending={descending}: first difference at position {at}: got id {rows[at]} ({values[(int)rows[at] - 1]}), expected id {expected[at]} ({values[(int)expected[at] - 1]})");
                    }
            }
            Assert.Empty(failures);
        }

        NpgsqlConnection.ClearAllPools();
    }

    private sealed class Sums : Migration
    {
        public override void Up(MigrationBuilder b) => b
            .CreateTable("atk4_sum", t => t.Column("id", ColumnType.Int64, false, true).DecimalColumn("v", 28, 0))
            .InsertData("atk4_sum", ["id", "v"], Enumerable.Range(1, 8).Select(i => new object?[] { (long)i, 9999999999999999999999999999m }).ToArray());
    }

    [SkippableFact(Skip = "HELD (section 803.8): ORML-527 owes the exact sum; routing record is the item ORML-527 itself, whose summary names finding R4-06 and this test (ORML-280 FULL pass on head 3b99bf3b, round 2)", DisplayName = "ATTACK R4-E4 the sum of eight 28-digit decimals is the same exact number on SQLite and on PostgreSQL")]
    public async Task The_exact_sum_is_the_same_on_both_engines()
    {
        var (lite, pg, server, files) = await OpenBothAsync();
        using (files)
        await using (server)
        await using (lite)
        await using (pg)
        {
            var contribution = MigrationContribution.For<Sums>("0001_atk4_sum", Reversibility.Reversible, overridesDown: false);
            var answers = new List<string>();
            foreach (var (name, db) in new[] { ("sqlite", lite), ("postgres", pg) })
            {
                await MigrationRunner.RunAsync(db.DataSource, db.Provider, [contribution]);
                var select = new Select(
                    [new Cast(new Aggregate(AggregateFn.DecimalSumOrZero, new ColumnRef("v")), CastType.Text)],
                    new TableRef("atk4_sum"));
                try
                {
                    answers.Add(name + "=" + (await db.RowsAsync(select, r => r.GetString(0))).Single());
                }
                catch (Exception e)
                {
                    answers.Add(name + "=ERR " + e.GetType().Name + ": " + e.Message[..Math.Min(100, e.Message.Length)]);
                }
            }
            Assert.True(answers.Select(a => a[(a.IndexOf('=', StringComparison.Ordinal) + 1)..]).Distinct().Count() == 1, string.Join(" | ", answers));
        }

        NpgsqlConnection.ClearAllPools();
    }
}
