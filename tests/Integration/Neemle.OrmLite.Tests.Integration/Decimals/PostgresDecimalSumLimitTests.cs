using System.Globalization;
using System.Linq.Expressions;
using Neemle.OrmLite.Generated;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Npgsql;

namespace Neemle.OrmLite.Tests.Integration.Decimals;

public sealed class PostgresDecimalSumLimitTests
{
    private const long Below = 1;
    private const long Above = 2;
    private const long Whole = 3;

    private static readonly (int Scale, string Name, Expression<Func<LimitSample, object?>> Column)[] Columns =
    [
        (1, "one", a => a.One),
        (2, "two", a => a.Two),
        (3, "three", a => a.Three),
        (4, "four", a => a.Four),
    ];

    private static string Power(char lead, int zeros) => lead + new string('0', zeros);

    private static decimal Unit(int scale) => decimal.Parse(Power('5', 27 - scale), CultureInfo.InvariantCulture);

    private sealed class Tables : Migration
    {
        public override void Up(MigrationBuilder b) => b
            .CreateTable("agg_limit", t => t.Column("id", ColumnType.Int64, false, true)
                .Column("bucket", ColumnType.Int64, false, false)
                .DecimalColumn("one", 28, 1)
                .DecimalColumn("two", 28, 2)
                .DecimalColumn("three", 28, 3)
                .DecimalColumn("four", 28, 4))
            .InsertData("agg_limit", ["id", "bucket", "one", "two", "three", "four"], Rows());

        private static object?[][] Rows()
        {
            var rows = new List<object?[]>();
            foreach (var (scale, _, _) in Columns)
                foreach (var (bucket, units) in new[] { (Below, 14), (Above, 16) })
                    foreach (var value in Enumerable.Repeat(Unit(scale), units).Append(0.5m))
                    {
                        var row = new object?[] { rows.Count + 1L, bucket, null, null, null, null };
                        row[scale + 1] = value;
                        rows.Add(row);
                    }
            return [.. rows];
        }
    }

    private static readonly MigrationContribution Contribution =
        MigrationContribution.For<Tables>("0001_agg_limit", Reversibility.Reversible, overridesDown: false);

    private static async Task<string> OutcomeAsync(Func<Task<object?>> read)
    {
        try
        {
            return ((decimal)(await read())!).ToString("0.####", CultureInfo.InvariantCulture);
        }
        catch (Exception fault)
        {
            return fault.GetType().Name;
        }
    }

    private static async Task<string[]> LibraryAsync(
        OrmContext db, long bucket, Expression<Func<LimitSample, object?>> column)
    {
        var plain = await OutcomeAsync(async () =>
            (await LimitSampleOrm.Query(db).Where(a => a.Bucket == bucket).AggregateSum(column).AggregatesAsync())
            .Single());
        var grouped = await OutcomeAsync(async () =>
        {
            var grouping = LimitSampleOrm.Query(db).Where(a => a.Bucket == bucket).GroupBy(a => a.Bucket);
            var sum = grouping.Sum<decimal>(column);
            return (await grouping.ToListAsync()).Single().Get(sum);
        });
        return [plain, grouped];
    }

    private static string Line(string road, int scale, long bucket, params string[] outcomes) =>
        road + " scale " + scale + " bucket " + bucket + ": " + string.Join(", ", outcomes);

    private static async Task SeedAsync(OrmContext lite, OrmContext pg, string database)
    {
        foreach (var db in new[] { lite, pg })
            await MigrationRunner.RunAsync(db.DataSource, db.Provider, [Contribution]);
        foreach (var (scale, name, _) in Columns)
            await PostgresServer.ExecAsync(database,
                $"INSERT INTO agg_limit (id, bucket, {name}) SELECT {scale * 100000} + i, {Whole}, "
                + $"{Power('5', 27 - scale)} FROM generate_series(1, {2 * (int)Math.Pow(10, scale)}) AS i; "
                + $"INSERT INTO agg_limit (id, bucket, {name}) VALUES ({scale * 100000}, {Whole}, 1)");
    }

    private static (long Bucket, string Lite, string Pg, string Trimmed)[] Cases(int scale)
    {
        var zeros = 28 - scale;
        var below = Power('7', zeros) + ".5";
        var above = Power('8', zeros) + ".5";
        var whole = Power('1', 27) + "1";
        var held = scale == 1 ? nameof(OverflowException) : above;
        return
        [
            (Below, below, below, below),
            (Above, held, nameof(OverflowException), held),
            (Whole, "", nameof(IndexOutOfRangeException), whole),
        ];
    }

    private static async Task<string> TrimmedAsync(NpgsqlConnection raw, string name, long bucket)
    {
        await using var command = new NpgsqlCommand(
            $"SELECT trim_scale(sum({name})) FROM agg_limit WHERE bucket = {bucket}", raw);
        return await OutcomeAsync(() => command.ExecuteScalarAsync());
    }

    private static async Task<(List<string> Expected, List<string> Actual)> ReadAsync(
        OrmContext lite, OrmContext pg, NpgsqlConnection raw)
    {
        var expected = new List<string>();
        var actual = new List<string>();
        foreach (var (scale, name, column) in Columns)
            foreach (var (bucket, sqlite, postgres, trimmed) in Cases(scale))
            {
                if (bucket != Whole)
                {
                    expected.Add(Line("sqlite", scale, bucket, sqlite, sqlite));
                    actual.Add(Line("sqlite", scale, bucket, await LibraryAsync(lite, bucket, column)));
                }

                expected.Add(Line("postgres", scale, bucket, postgres, postgres));
                actual.Add(Line("postgres", scale, bucket, await LibraryAsync(pg, bucket, column)));

                expected.Add(Line("trim_scale", scale, bucket, trimmed));
                actual.Add(Line("trim_scale", scale, bucket, await TrimmedAsync(raw, name, bucket)));
            }

        return (expected, actual);
    }

    [SkippableFact(DisplayName = "ORML-527 AC4 where a PostgreSQL sum over a column of scale 1 to 4 stops being read")]
    public async Task The_sum_limit_at_column_scale_one_to_four()
    {
        SqliteProviderFactory.Register();
        PostgresProviderFactory.Register();
        using var files = new SqliteFiles();
        await using var lite = await OrmLite.OpenAsync(
            new OrmLiteOptions { Provider = "sqlite", Path = files.Path("limit.db") });
        await using var server = PostgresServer.Require();
        var database = await server.CreateDatabaseAsync();
        await using var pg = await OrmLite.OpenAsync(
            new OrmLiteOptions { Provider = "postgres", ConnectionString = database, Pooling = false });
        await SeedAsync(lite, pg, database);

        await using var raw = new NpgsqlConnection(database);
        await raw.OpenAsync();
        var (expected, actual) = await ReadAsync(lite, pg, raw);

        var seen = string.Join('\n', actual);
        Assert.True(string.Join('\n', expected) == seen, "read:\n" + seen);
        NpgsqlConnection.ClearAllPools();
    }
}
