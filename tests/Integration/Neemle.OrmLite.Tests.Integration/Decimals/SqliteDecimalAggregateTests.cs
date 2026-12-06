using System.Data.Common;
using System.Globalization;
using Microsoft.Data.Sqlite;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Sqlite;
using static Neemle.OrmLite.Tests.DecimalRows;
using static Neemle.OrmLite.Tests.Integration.Decimals.SqliteDecimalSql;

namespace Neemle.OrmLite.Tests.Integration.Decimals;

// ORML-527 on the Integration tier, SQLite only (no server needed): the aggregates orm_decimal_sum and
// orm_decimal_average as the real SQLite engine runs them through the registered functions, with the rows of the Unit
// tier (tests/Common DecimalRows) and the oracles of the Unit tier (hand-stated constants, DecimalOracle). The name has
// no "Postgres" in it: the PostgreSQL parity of the same rows is PostgresDecimalAggregateParityTests.
public sealed class SqliteDecimalAggregateTests
{
    private sealed class Tables : Migration
    {
        public override void Up(MigrationBuilder b) => b
            .CreateTable("agg_whole", t => t.Column("id", ColumnType.Int64, false, true).DecimalColumn("v", 28, 0))
            .CreateTable("agg_cents", t => t.Column("id", ColumnType.Int64, false, true).DecimalColumn("v", 28, 2))
            .CreateTable("agg_empty", t => t.Column("id", ColumnType.Int64, false, true).DecimalColumn("v", 28, 2))
            .InsertData("agg_whole", ["id", "v"], Eight(9999999999999999999999999999m))
            .InsertData("agg_cents", ["id", "v"], Eight(99999999999999999999999999.99m))
            .InsertData("agg_empty", ["id", "v"], [[1L, null], [2L, null], [3L, null]]);

        private static object?[][] Eight(decimal value) =>
            [.. Enumerable.Range(1, 8).Select(i => new object?[] { (long)i, value })];
    }

    private static readonly MigrationContribution Contribution =
        MigrationContribution.For<Tables>("0001_agg_tables", Reversibility.Reversible, overridesDown: false);

    [Fact(DisplayName = "ORML-527 R1-R4 the sum through the registered function is exact whatever its size")]
    public async Task Sums_are_exact()
    {
        var (db, files, connection) = await OpenAsync();
        using (files)
        await using (db)
        await using (connection)
        {
            foreach (var (values, expected) in Sums)
            {
                var text = await SumAsync(connection, values);
                Assert.True(expected == text, $"{string.Join(",", values)}: want {expected}, got {text}");
            }
        }
    }

    [Fact(DisplayName = "ORML-527 R5 the average through the registered function is rounded once, half away from zero")]
    public async Task Averages_are_rounded_once()
    {
        var (db, files, connection) = await OpenAsync();
        using (files)
        await using (db)
        await using (connection)
        {
            foreach (var (values, places, expected) in Averages)
                Assert.True(
                    expected == await AverageAsync(connection, values, places),
                    $"{string.Join(",", values)} at {places}: want {expected}");
        }
    }

    [Fact(DisplayName = "ORML-527 R5 a scale outside 0 to 28 is refused, even 2^32 + 2, only with a value")]
    public async Task A_scale_outside_the_range_is_refused()
    {
        var (db, files, connection) = await OpenAsync();
        using (files)
        await using (db)
        await using (connection)
        {
            foreach (var places in new long[] { -1, 29, 4294967298, long.MinValue })
            {
                var refusal = await Assert.ThrowsAsync<SqliteException>(
                    () => AverageAsync(connection, ["1.234"], places));
                Assert.Contains("28", refusal.Message, StringComparison.Ordinal);
                Assert.Null(await AverageAsync(connection, [], places));
            }
        }
    }

    [Fact(DisplayName = "ORML-527 R6 a text decimal.Parse refuses is refused as before: only the sum is unbounded")]
    public async Task An_input_that_is_no_decimal_is_refused()
    {
        var (db, files, connection) = await OpenAsync();
        using (files)
        await using (db)
        await using (connection)
        {
            string[] refused = [DecimalMax[..^1] + "6", "123456789012345678901234567890", "abc", "1e3", string.Empty];
            foreach (var text in refused)
                await Assert.ThrowsAsync<SqliteException>(() => SumAsync(connection, ["1", text]));
        }
    }

    [Fact(DisplayName = "ORML-527 R4 two groups of one statement never meet, a wide total included")]
    public async Task Two_groups_never_meet()
    {
        var (db, files, connection) = await OpenAsync();
        using (files)
        await using (db)
        await using (connection)
        {
            var rows = new List<string> { "('1.5', 1)", "('2.5', 1)", "('9', 3)", "(NULL, 4)" };
            rows.AddRange(Enumerable.Repeat("('" + Nines + "', 2)", 8));
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT column2, orm_decimal_sum(column1), orm_decimal_average(column1, 1) "
                + "FROM (VALUES " + string.Join(", ", rows) + ") GROUP BY column2 ORDER BY column2";
            var seen = new List<string?>();
            await using var reader = await command.ExecuteReaderAsync();
            while (await reader.ReadAsync())
                seen.Add(reader.GetInt64(0) + "|" + (reader.IsDBNull(1) ? null : reader.GetString(1)) + "|"
                    + (reader.IsDBNull(2) ? null : reader.GetString(2)));

            Assert.Equal(
                ["1|4.0|2.0", "2|79999999999999999999999999992|9999999999999999999999999999", "3|9|9", "4||"], seen);
        }
    }

    [Fact(DisplayName = "ORML-527 R1 R2 the typed sum of a decimal column is exact, with 0 and 2 decimals")]
    public async Task The_typed_sum_of_a_column_is_exact()
    {
        var (db, files, connection) = await OpenAsync();
        using (files)
        await using (db)
        await using (connection)
        {
            await MigrationRunner.RunAsync(db.DataSource, db.Provider, [Contribution]);
            async Task<string?> Typed(string table)
            {
                var sum = new Aggregate(AggregateFn.DecimalSumOrZero, new ColumnRef("v"));
                var select = new Select([new Cast(sum, CastType.Text)], new TableRef(table));
                return (await db.RowsAsync(select, r => r.GetString(0))).Single();
            }

            Assert.Equal("79999999999999999999999999992", await Typed("agg_whole"));
            Assert.Equal("799999999999999999999999999.92", await Typed("agg_cents"));
            Assert.Equal("0", await Typed("agg_empty"));
        }
    }

    private static async Task<List<string>> KeptAsync(DbConnection connection, string clause)
    {
        var rows = Enumerable.Repeat("('" + Nines + "', 'a')", 8).Concat(Enumerable.Repeat("('" + Nines + "', 'b')", 7))
            .Append("('9999999999999999999999999998', 'b')").Append("('9', 'c')");
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT column2 FROM (VALUES " + string.Join(", ", rows) + ") GROUP BY column2 "
            + clause + " ORDER BY orm_decimal_sum(column1) COLLATE orm_decimal DESC";
        var kept = new List<string>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync()) kept.Add(reader.GetString(0));
        return kept;
    }

    [Fact(DisplayName = "ORML-527 a sum past 28 digits orders and compares exactly in SQL, and is no C# decimal")]
    public async Task A_wide_sum_is_exact_in_sql_and_not_a_decimal()
    {
        var (db, files, connection) = await OpenAsync();
        using (files)
        await using (db)
        await using (connection)
        {
            const string Having = "HAVING orm_decimal_sum(column1) COLLATE orm_decimal ";
            var above = await KeptAsync(connection, Having + "> '10'");
            var equal = await KeptAsync(connection, Having + "= '79999999999999999999999999991'");
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT orm_decimal_sum(column1) FROM " + RowsOf(8);
            for (var i = 0; i < 8; i++) command.Parameters.Add(new SqliteParameter("@p" + i, Nines));
            await using var wide = await command.ExecuteReaderAsync();
            Assert.True(await wide.ReadAsync());

            Assert.Equal(["a", "b"], above);
            Assert.Equal(["b"], equal);
            Assert.Throws<OverflowException>(() => wide.GetDecimal(0));
            Assert.Equal("79999999999999999999999999992", wide.GetString(0));
        }
    }

    [Fact(DisplayName = "ORML-527 R8 the sum and the average write their sign with the invariant culture")]
    public async Task The_text_ignores_the_current_culture()
    {
        var (db, files, connection) = await OpenAsync();
        using (files)
        await using (db)
        await using (connection)
        {
            var odd = (CultureInfo)CultureInfo.InvariantCulture.Clone();
            odd.NumberFormat.NegativeSign = "~";
            var before = CultureInfo.CurrentCulture;
            string?[] seen;
            try
            {
                // No await between the culture change and its restore: SQLite folds the rows on this thread.
                CultureInfo.CurrentCulture = odd;
                var wide = Sync(connection, [.. Repeat("-" + Nines, 8), "-8"]);
                seen = [Sync(connection, "-5", "2"), wide, Mean(connection)];
            }
            finally
            {
                CultureInfo.CurrentCulture = before;
            }

            Assert.Equal(["-3", "-80000000000000000000000000000", "-2"], seen);
        }
    }

    private static string? Sync(DbConnection connection, params string?[] values)
    {
        var sql = "SELECT orm_decimal_sum(column1) FROM " + RowsOf(values.Length);
        using var command = Command(connection, sql, values);
        return (string?)command.ExecuteScalar();
    }

    private static string? Mean(DbConnection connection)
    {
        string?[] values = ["-1", "-2"];
        using var command = Command(connection, "SELECT orm_decimal_average(column1, 0) FROM " + RowsOf(2), values);
        return (string?)command.ExecuteScalar();
    }

    [Fact(DisplayName = "ORML-527 R7 a seeded differential over random texts of 1 to 28 digits equals the oracle")]
    public async Task A_seeded_differential_agrees_with_the_oracle()
    {
        var (db, files, connection) = await OpenAsync();
        using (files)
        await using (db)
        await using (connection)
        {
            var random = new Random(5273);
            for (var round = 0; round < 60; round++)
            {
                var values = Enumerable.Range(0, random.Next(1, 201))
                    .Select(_ => random.Next(8) == 0 ? null : RandomText(random)).ToArray();
                var places = random.Next(0, 29);

                Assert.True(DecimalOracle.Sum(values) == await SumAsync(connection, values), $"sum, round {round}");
                Assert.True(
                    DecimalOracle.Average(values, places) == await AverageAsync(connection, values, places),
                    $"average at {places}, round {round}");
            }
        }
    }
}
