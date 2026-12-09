// Provenance (section 803.8): The_exact_sum_is_the_same_on_both_engines is attempt E4 of ORML-280, FULL, round 2 (fix-
// verification pass on head 3b99bf3b, held on origin/orm-audit/orml-280-r4-held as AttackR4EngineShapesTests, finding
// R4-06), written by the lane that runs the pass. ORML-527 owes it; it is taken here unskipped, its body unchanged
// except that the Sums migration is named Tables and holds two more tables, and that the answers are also compared with
// the hand-stated sum. No allow-list line exists on main, none to remove.
using System.Data.Common;
using System.Globalization;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Npgsql;
using NpgsqlTypes;
using static Neemle.OrmLite.Tests.DecimalRows;
using static Neemle.OrmLite.Tests.Integration.Decimals.SqliteDecimalSql;

namespace Neemle.OrmLite.Tests.Integration.Decimals;

// ORML-527 on the Integration tier, both engines: the decimal sum of SQLite (the aggregate orm_decimal_sum through the
// registered function) and the sum of PostgreSQL (its own numeric SUM) of the same texts are the same number, and so
// are the average of SQLite and round(avg(x), t) of PostgreSQL where PostgreSQL's own division keeps the digits the
// stated scale asks for (its quotient has about 16 significant digits, so the average rows here are short). SQLite
// writes the scale of the texts, PostgreSQL the scale of its column or of its numeric: numbers are compared by value
// after trailing zeros are dropped, and the ticket row (28 nines) by TEXT. Skippable on ORMLITE_TEST_POSTGRES like
// AttackSpellingParityTests.
public sealed class PostgresDecimalAggregateParityTests
{
    private sealed class Tables : Migration
    {
        public override void Up(MigrationBuilder b) => b
            .CreateTable("atk4_sum", t => t.Column("id", ColumnType.Int64, false, true).DecimalColumn("v", 28, 0))
            .InsertData("atk4_sum", ["id", "v"], Eight(9999999999999999999999999999m))
            .CreateTable("atk4_cents", t => t.Column("id", ColumnType.Int64, false, true).DecimalColumn("v", 28, 2))
            .InsertData("atk4_cents", ["id", "v"], Eight(99999999999999999999999999.99m))
            .CreateTable("atk4_pair", t => t.Column("id", ColumnType.Int64, false, true).DecimalColumn("v", 28, 0))
            .InsertData("atk4_pair", ["id", "v"], Eight(9999999999999999999999999999m)[..2]);

        private static object?[][] Eight(decimal value) =>
            [.. Enumerable.Range(1, 8).Select(i => new object?[] { (long)i, value })];
    }

    private static readonly MigrationContribution Contribution =
        MigrationContribution.For<Tables>("0001_atk4_sum", Reversibility.Reversible, overridesDown: false);

    private static async Task<(OrmContext Lite, OrmContext Pg, PostgresServer Server, SqliteFiles Files)>
        OpenBothAsync()
    {
        SqliteProviderFactory.Register();
        PostgresProviderFactory.Register();
        var files = new SqliteFiles();
        var lite = await OrmLite.OpenAsync(new OrmLiteOptions { Provider = "sqlite", Path = files.Path("atk4b.db") });
        var server = PostgresServer.Require();
        var database = await server.CreateDatabaseAsync();
        var options = new OrmLiteOptions { Provider = "postgres", ConnectionString = database, Pooling = false };
        return (lite, await OrmLite.OpenAsync(options), server, files);
    }

    private static Select TypedSum(string table, bool asText)
    {
        var sum = new Aggregate(AggregateFn.DecimalSumOrZero, new ColumnRef("v"));
        Node item = asText ? new Cast(sum, CastType.Text) : sum;
        return new Select([item], new TableRef(table));
    }

    [SkippableFact(
        DisplayName = "ATTACK R4-E4 the sum of eight 28-digit decimals is the same number on SQLite and on PostgreSQL")]
    public async Task The_exact_sum_is_the_same_on_both_engines()
    {
        var (lite, pg, server, files) = await OpenBothAsync();
        using (files)
        await using (server)
        await using (lite)
        await using (pg)
        {
            var answers = new List<string>();
            foreach (var (name, db) in new[] { ("sqlite", lite), ("postgres", pg) })
            {
                await MigrationRunner.RunAsync(db.DataSource, db.Provider, [Contribution]);
                try
                {
                    var rows = await db.RowsAsync(TypedSum("atk4_sum", true), r => r.GetString(0));
                    answers.Add(name + "=" + rows.Single());
                }
                catch (Exception e)
                {
                    var message = e.Message[..Math.Min(100, e.Message.Length)];
                    answers.Add(name + "=ERR " + e.GetType().Name + ": " + message);
                }
            }
            Assert.True(
                answers.Select(a => a[(a.IndexOf('=', StringComparison.Ordinal) + 1)..]).Distinct().Count() == 1,
                string.Join(" | ", answers));
            Assert.Equal(["sqlite=79999999999999999999999999992", "postgres=79999999999999999999999999992"], answers);
        }

        NpgsqlConnection.ClearAllPools();
    }

    [SkippableFact(DisplayName = "ORML-527 R2 eight decimals with two places sum to the same text on both engines")]
    public async Task The_scaled_sum_is_the_same_text_on_both_engines()
    {
        var (lite, pg, server, files) = await OpenBothAsync();
        using (files)
        await using (server)
        await using (lite)
        await using (pg)
        {
            var answers = new List<string>();
            foreach (var db in new[] { lite, pg })
            {
                await MigrationRunner.RunAsync(db.DataSource, db.Provider, [Contribution]);
                answers.AddRange(await db.RowsAsync(TypedSum("atk4_cents", true), r => r.GetString(0)));
            }

            Assert.Equal(["799999999999999999999999999.92", "799999999999999999999999999.92"], answers);
        }

        NpgsqlConnection.ClearAllPools();
    }

    // Trailing zeros of the fraction dropped: the same number, whatever scale an engine writes it with.
    private static string? Plain(string? number)
    {
        if (number is null || !number.Contains('.', StringComparison.Ordinal)) return number;
        var trimmed = number.TrimEnd('0').TrimEnd('.');
        return trimmed == "-0" ? "0" : trimmed;
    }

    private static string RowsOfPostgres(int count)
    {
        if (count == 0) return "(SELECT NULL::text AS x WHERE false) AS t";
        var rows = Enumerable.Range(0, count).Select(i => "(@p" + i + "::text)");
        return "(VALUES " + string.Join(", ", rows) + ") AS t(x)";
    }

    private static async Task<string?> PostgresAsync(NpgsqlConnection connection, string select, string?[] values)
    {
        await using var command = new NpgsqlCommand(select + " FROM " + RowsOfPostgres(values.Length), connection);
        for (var i = 0; i < values.Length; i++)
            command.Parameters.Add(
                new NpgsqlParameter("p" + i, NpgsqlDbType.Text) { Value = values[i] ?? (object)DBNull.Value });
        return await command.ExecuteScalarAsync() as string;
    }

    private static Task<string?> PostgresSumAsync(NpgsqlConnection connection, string?[] values) =>
        PostgresAsync(connection, "SELECT sum(x::numeric)::text", values);

    private static Task<string?> PostgresAverageAsync(NpgsqlConnection connection, string?[] values, long places) =>
        PostgresAsync(connection, $"SELECT round(avg(x::numeric), {places})::text", values);

    private static async Task<(NpgsqlConnection Pg, PostgresServer Server, DbConnection Lite, OrmContext Db,
        SqliteFiles Files)> OpenRawAsync()
    {
        var (db, files, lite) = await OpenAsync();
        var server = PostgresServer.Require();
        var pg = new NpgsqlConnection(await server.CreateDatabaseAsync());
        await pg.OpenAsync();
        return (pg, server, lite, db, files);
    }

    [SkippableFact(DisplayName = "ORML-527 R1-R4 the rows of the sum are the same number on SQLite and on PostgreSQL")]
    public async Task The_hand_rows_sum_to_the_same_number_on_both_engines()
    {
        var (pg, server, lite, db, files) = await OpenRawAsync();
        using (files)
        await using (server)
        await using (db)
        await using (lite)
        await using (pg)
        {
            foreach (var (values, expected) in Sums)
            {
                var text = string.Join(",", values);
                Assert.True(Plain(expected) == Plain(await SumAsync(lite, values)), "sqlite " + text);
                Assert.True(Plain(expected) == Plain(await PostgresSumAsync(pg, values)), "postgres " + text);
            }
        }

        NpgsqlConnection.ClearAllPools();
    }

    [SkippableFact(DisplayName = "ORML-527 R5 the short rows of the average are the same number on both engines")]
    public async Task The_short_hand_rows_average_to_the_same_number_on_both_engines()
    {
        var (pg, server, lite, db, files) = await OpenRawAsync();
        using (files)
        await using (server)
        await using (db)
        await using (lite)
        await using (pg)
        {
            var short_ = Averages.Where(r => r.Places <= 4 && r.Values.All(v => (v?.Length ?? 0) <= 8));
            foreach (var (values, places, expected) in short_)
            {
                var text = string.Join(",", values) + " at " + places;
                Assert.True(Plain(expected) == Plain(await AverageAsync(lite, values, places)), "sqlite " + text);
                var postgres = await PostgresAverageAsync(pg, values, places);
                Assert.True(Plain(expected) == Plain(postgres), "postgres " + text);
            }
        }

        NpgsqlConnection.ClearAllPools();
    }

    private static string? ShortText(Random random, string? value) => value is null ? null
        : random.Next(1, 7).ToString(CultureInfo.InvariantCulture) + "."
            + random.Next(0, 10000).ToString("D4", CultureInfo.InvariantCulture);

    [SkippableFact(DisplayName = "ORML-527 R7 a seeded differential: SQLite equals the oracle, PostgreSQL SQLite")]
    public async Task A_seeded_differential_agrees_on_both_engines()
    {
        var (pg, server, lite, db, files) = await OpenRawAsync();
        using (files)
        await using (server)
        await using (db)
        await using (lite)
        await using (pg)
        {
            var random = new Random(5274);
            for (var round = 0; round < 40; round++)
            {
                var values = Enumerable.Range(0, random.Next(1, 201))
                    .Select(_ => random.Next(8) == 0 ? null : RandomText(random)).ToArray();
                var small = values.Select(v => ShortText(random, v)).ToArray();
                var places = random.Next(0, 5);
                var sqliteSum = await SumAsync(lite, values);
                var sqliteMean = await AverageAsync(lite, small, places);

                Assert.True(DecimalOracle.Sum(values) == sqliteSum, $"sqlite sum, round {round}");
                var postgresSum = await PostgresSumAsync(pg, values);
                Assert.True(Plain(sqliteSum) == Plain(postgresSum), $"postgres sum, round {round}");
                Assert.True(
                    Plain(sqliteMean) == Plain(await PostgresAverageAsync(pg, small, places)),
                    $"average at {places}, round {round}");
            }
        }

        NpgsqlConnection.ClearAllPools();
    }

    // 2 x (10^28 - 1) has 29 digits and is below decimal.MaxValue (about 7.9 x 10^28): the number of digits alone does
    // not stop a typed read.
    [SkippableFact(DisplayName = "ORML-527 a sum of 29 digits below decimal.MaxValue is read as a decimal on both")]
    public async Task A_29_digit_sum_inside_the_range_is_read_as_a_decimal()
    {
        var (lite, pg, server, files) = await OpenBothAsync();
        using (files)
        await using (server)
        await using (lite)
        await using (pg)
        {
            foreach (var db in new[] { lite, pg })
            {
                await MigrationRunner.RunAsync(db.DataSource, db.Provider, [Contribution]);
                var rows = await db.RowsAsync(TypedSum("atk4_pair", false), r => r.GetDecimal(0));

                Assert.Equal([19999999999999999999999999998m], rows);
            }
        }

        NpgsqlConnection.ClearAllPools();
    }

    [SkippableFact(DisplayName = "ORML-527 a sum past decimal.MaxValue is no C# decimal: only its text is exact")]
    public async Task A_wide_sum_cannot_be_read_as_a_decimal()
    {
        var (lite, pg, server, files) = await OpenBothAsync();
        using (files)
        await using (server)
        await using (lite)
        await using (pg)
        {
            var faults = new List<Exception?>();
            foreach (var db in new[] { lite, pg })
            {
                await MigrationRunner.RunAsync(db.DataSource, db.Provider, [Contribution]);
                var read = TypedSum("atk4_sum", false);
                faults.Add(await Record.ExceptionAsync(async () => await db.RowsAsync(read, r => r.GetDecimal(0))));
            }

            Assert.IsType<OverflowException>(faults[0]);
            Assert.IsType<OverflowException>(faults[1]);
        }

        NpgsqlConnection.ClearAllPools();
    }
}
