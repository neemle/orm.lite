using System.Linq.Expressions;
using Neemle.OrmLite.Generated;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Npgsql;

namespace Neemle.OrmLite.Tests.Integration.Decimals;

[Table("agg_mean")]
public sealed class MeanSample
{
    [Key] public long Id { get; set; }

    public long Bucket { get; set; }

    public long Rank { get; set; }

    [Numeric(28, 0)] public decimal? Whole { get; set; }

    [Numeric(28, 28)] public decimal? Fraction { get; set; }
}

[Table("agg_huge")]
public sealed class HugeSample
{
    [Key] public long Id { get; set; }

    public long Bucket { get; set; }

    [Numeric(28, 0)] public decimal Whole { get; set; }
}

[Table("agg_total")]
public sealed class TotalSample
{
    [Key] public long Id { get; set; }

    public long Bucket { get; set; }

    [Numeric(28, 8)] public decimal Amount { get; set; }
}

public sealed class PostgresDecimalMeanTests
{
    private const decimal Below = 0.4999999999999999999999999999m;

    private sealed class Tables : Migration
    {
        public override void Up(MigrationBuilder b) => b
            .CreateTable("agg_mean", t => t.Column("id", ColumnType.Int64, false, true)
                .Column("bucket", ColumnType.Int64, false, false)
                .Column("rank", ColumnType.Int64, false, false)
                .DecimalColumn("whole", 28, 0)
                .DecimalColumn("fraction", 28, 28))
            .InsertData("agg_mean", ["id", "bucket", "rank", "whole", "fraction"], Rows());

        private static object?[][] Rows()
        {
            (long Bucket, long Rank, decimal? Whole, decimal? Fraction)[] rows =
            [
                (1, 0, 100000000000000000m, null),
                (1, 0, 100000000000000000m, null),
                (1, 0, 100000000000000001m, null),
                (2, 0, 100000000000000000000m, null),
                (2, 0, 100000000000000000000m, null),
                (2, 0, 100000000000000000001m, null),
                (3, 0, 1m, null),
                (3, 0, 0m, null),
                (3, 0, 0m, null),
                (4, 1, 1m, null),
                (4, 2, 2m, null),
                (5, 0, -1m, null),
                (5, 0, -2m, null),
                (6, 0, null, 0.125m),
                (7, 0, null, Below),
                (7, 0, null, Below),
                (7, 0, null, 0.5m),
                (8, 0, null, null),
                (8, 0, 1m, null),
                (8, 0, 2m, null),
                (9, 0, null, null),
                (9, 0, null, null),
                (10, 0, 100000000000000000m, null),
                (10, 0, 100000000000000000m, null),
                (10, 0, 100000000000000002m, null),
            ];
            return [.. rows.Select((r, i) => new object?[] { i + 1L, r.Bucket, r.Rank, r.Whole, r.Fraction })];
        }
    }

    private static readonly MigrationContribution Contribution =
        MigrationContribution.For<Tables>("0001_agg_mean", Reversibility.Reversible, overridesDown: false);

    private static readonly (long Bucket, Expression<Func<MeanSample, object?>> Column, int Scale, decimal? Mean)[]
        Means =
        [
            (1, a => a.Whole, 4, 100000000000000000.3333m),
            (2, a => a.Whole, 2, 100000000000000000000.33m),
            (3, a => a.Whole, 28, 0.3333333333333333333333333333m),
            (4, a => a.Whole, 0, 2m),
            (5, a => a.Whole, 0, -2m),
            (6, a => a.Fraction, 2, 0.13m),
            (7, a => a.Fraction, 0, 0m),
            (8, a => a.Whole, 1, 1.5m),
            (9, a => a.Whole, 2, null),
            (4, a => a.Rank, 1, 1.5m),
        ];

    private static Query<MeanSample> Bucket(OrmContext db, long bucket) =>
        MeanSampleOrm.Query(db).Where(a => a.Bucket == bucket);

    private static async Task<(OrmContext Lite, OrmContext Pg, PostgresServer Server, SqliteFiles Files)>
        OpenBothAsync()
    {
        SqliteProviderFactory.Register();
        PostgresProviderFactory.Register();
        var files = new SqliteFiles();
        var lite = await OrmLite.OpenAsync(new OrmLiteOptions { Provider = "sqlite", Path = files.Path("mean.db") });
        var server = PostgresServer.Require();
        var database = await server.CreateDatabaseAsync();
        var options = new OrmLiteOptions { Provider = "postgres", ConnectionString = database, Pooling = false };
        return (lite, await OrmLite.OpenAsync(options), server, files);
    }

    [SkippableFact(DisplayName = "ORML-527 AC6 AvgDecimal is the mean rounded once on SQLite and on PostgreSQL")]
    public async Task The_decimal_average_is_exact_on_both_engines()
    {
        var (lite, pg, server, files) = await OpenBothAsync();
        using (files)
        await using (server)
        await using (lite)
        await using (pg)
        {
            foreach (var (name, db) in new[] { ("sqlite", lite), ("postgres", pg) })
            {
                await MigrationRunner.RunAsync(db.DataSource, db.Provider, [Contribution]);
                foreach (var (bucket, column, scale, expected) in Means)
                {
                    var plain = (await Bucket(db, bucket).AggregateAvgDecimal(column, scale).AggregatesAsync())
                        .Single();
                    var grouping = Bucket(db, bucket).GroupBy(a => a.Bucket);
                    var mean = grouping.AvgDecimal(column, scale);
                    var grouped = (await grouping.ToListAsync()).Single().Get(mean);

                    var at = name + ", bucket " + bucket + " at " + scale;
                    Assert.True(expected == (decimal?)plain, at + ": AggregatesAsync " + plain);
                    Assert.True(expected == grouped, at + ": GroupBy " + grouped);
                }

                Assert.Null((await Bucket(db, 99).AggregateAvgDecimal(a => a.Whole, 2).AggregatesAsync()).Single());
            }
        }

        NpgsqlConnection.ClearAllPools();
    }

    private sealed class HugeTables : Migration
    {
        public override void Up(MigrationBuilder b) => b
            .CreateTable("agg_huge", t => t.Column("id", ColumnType.Int64, false, true)
                .Column("bucket", ColumnType.Int64, false, false)
                .DecimalColumn("whole", 28, 0))
            .InsertData("agg_huge", ["id", "bucket", "whole"], Rows());

        private static object?[][] Rows()
        {
            (long Bucket, decimal Whole)[] rows =
            [
                (1, 1000000000000000000000000m),
                (1, 1000000000000000000000001m),
                (2, 10000000000000000000000000m),
                (2, 10000000000000000000000001m),
                (3, -1000000000000000000000000m),
                (3, -1000000000000000000000001m),
                (4, 10m),
                (4, 10m),
                (4, 11m),
            ];
            return [.. rows.Select((r, i) => new object?[] { i + 1L, r.Bucket, r.Whole })];
        }
    }

    private static readonly MigrationContribution HugeContribution =
        MigrationContribution.For<HugeTables>("0001_agg_huge", Reversibility.Reversible, overridesDown: false);

    private static Query<HugeSample> Huge(OrmContext db, long bucket) =>
        HugeSampleOrm.Query(db).Where(a => a.Bucket == bucket);

    private static async Task DriverAsync<TFault>(NpgsqlConnection connection, string select)
        where TFault : Exception
    {
        await using var command = new NpgsqlCommand(select, connection);
        await Assert.ThrowsAsync<TFault>(() => command.ExecuteScalarAsync());
    }

    [SkippableFact(DisplayName = "ORML-527 AC6 a mean near 1e24 that a decimal holds is read on both engines")]
    public async Task A_huge_mean_is_read_on_both_engines()
    {
        var (lite, pg, server, files) = await OpenBothAsync();
        using (files)
        await using (server)
        await using (lite)
        await using (pg)
        {
            await using (var raw = new NpgsqlConnection(await server.CreateDatabaseAsync()))
            {
                await raw.OpenAsync();
                await DriverAsync<IndexOutOfRangeException>(raw, "SELECT round(1000000000000000000000000.5, 8)");
                await DriverAsync<OverflowException>(raw, "SELECT round(10000000000000000000000000.5, 4)");
                await DriverAsync<OverflowException>(raw, "SELECT round(1000000000000000000000000000.5, 2)");
            }

            (long Bucket, int Scale, decimal Mean)[] means =
            [
                (1, 8, 1000000000000000000000000.5m),
                (2, 4, 10000000000000000000000000.5m),
                (3, 8, -1000000000000000000000000.5m),
            ];
            foreach (var (name, db) in new[] { ("sqlite", lite), ("postgres", pg) })
            {
                await MigrationRunner.RunAsync(db.DataSource, db.Provider, [HugeContribution]);
                foreach (var (bucket, scale, expected) in means)
                {
                    var plain = (await Huge(db, bucket).AggregateAvgDecimal(a => a.Whole, scale).AggregatesAsync())
                        .Single();
                    var grouping = Huge(db, bucket).GroupBy(a => a.Bucket);
                    var mean = grouping.AvgDecimal(a => a.Whole, scale);
                    var grouped = (await grouping.ToListAsync()).Single().Get(mean);

                    var at = name + ", bucket " + bucket + " at " + scale;
                    Assert.True(expected == (decimal?)plain, at + ": AggregatesAsync " + plain);
                    Assert.True(expected == grouped, at + ": GroupBy " + grouped);
                }

                await Assert.ThrowsAsync<OverflowException>(
                    () => Huge(db, 4).AggregateAvgDecimal(a => a.Whole, 28).AggregatesAsync());
            }
        }

        NpgsqlConnection.ClearAllPools();
    }

    [SkippableFact(DisplayName = "ORML-527 AC7 a sum near 1e24 with a fraction is read on PostgreSQL")]
    public async Task A_huge_sum_is_read()
    {
        PostgresProviderFactory.Register();
        await using (var server = PostgresServer.Require())
        {
            var database = await server.CreateDatabaseAsync();
            var options = new OrmLiteOptions { Provider = "postgres", ConnectionString = database, Pooling = false };
            await using var db = await OrmLite.OpenAsync(options);
            await using (var raw = new NpgsqlConnection(database))
            {
                await raw.OpenAsync();
                await using (var seed = new NpgsqlCommand(
                    "CREATE TABLE agg_total (id bigserial PRIMARY KEY, bucket bigint NOT NULL, "
                    + "amount numeric(28,8) NOT NULL); "
                    + "INSERT INTO agg_total (bucket, amount) SELECT b.bucket, b.sign * 99999999999999999999 "
                    + "FROM (VALUES (1, 1), (2, -1)) AS b(bucket, sign), generate_series(1, 10000); "
                    + "INSERT INTO agg_total (bucket, amount) VALUES (1, 10000.5), (2, -10000.5)", raw))
                    await seed.ExecuteNonQueryAsync();

                await DriverAsync<IndexOutOfRangeException>(raw, "SELECT sum(amount) FROM agg_total WHERE bucket = 1");
                await DriverAsync<IndexOutOfRangeException>(raw, "SELECT 10000000000000000000000000001.00");
            }

            foreach (var (bucket, expected) in new[]
                     {
                         (1L, 1000000000000000000000000.5m),
                         (2L, -1000000000000000000000000.5m),
                     })
            {
                var query = TotalSampleOrm.Query(db).Where(a => a.Bucket == bucket);
                var plain = (await query.AggregateSum(a => a.Amount).AggregatesAsync()).Single();
                var grouping = TotalSampleOrm.Query(db).Where(a => a.Bucket == bucket).GroupBy(a => a.Bucket);
                var sum = grouping.Sum<decimal>(a => a.Amount);
                var nullable = grouping.Sum<decimal?>(a => a.Amount);
                var row = (await grouping.ToListAsync()).Single();

                Assert.Equal((decimal?)expected, (decimal?)plain);
                Assert.Equal(expected, row.Get(sum));
                Assert.Equal((decimal?)expected, row.Get(nullable));
            }
        }

        NpgsqlConnection.ClearAllPools();
    }

    [SkippableFact(DisplayName = "ORML-527 AC6 Having and OrderBy see the digits past the seventeenth")]
    public async Task Having_and_order_use_the_exact_average()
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
                var ordered = MeanSampleOrm.Query(db).Where(a => a.Bucket == 1 || a.Bucket == 10)
                    .GroupBy(a => a.Bucket);
                ordered.OrderBy(ordered.AvgDecimal(a => a.Whole, 4), descending: true);
                var filtered = MeanSampleOrm.Query(db).Where(a => a.Bucket == 1 || a.Bucket == 10)
                    .GroupBy(a => a.Bucket);
                filtered.Having(filtered.AvgDecimal(a => a.Whole, 4), CompareOp.Greater,100000000000000000.5m);

                Assert.Equal([10L, 1L], (await ordered.ToListAsync()).Select(row => row.Key).ToList());
                Assert.Equal([10L], (await filtered.ToListAsync()).Select(row => row.Key).ToList());
            }
        }

        NpgsqlConnection.ClearAllPools();
    }

    [SkippableFact(DisplayName = "ORML-527 AC7 PostgreSQL refuses the typed reads of an inexact average")]
    public async Task The_typed_reads_of_an_inexact_average_are_refused()
    {
        var (lite, pg, server, files) = await OpenBothAsync();
        using (files)
        await using (server)
        await using (lite)
        await using (pg)
        {
            const long wide = InexactDecimalModel.WideAverage;
            await MigrationRunner.RunAsync(pg.DataSource, pg.Provider, [InexactDecimalModel.Contribution]);

            await Assert.ThrowsAsync<OverflowException>(
                () => InexactDecimalModel.Bucket(pg, wide).AggregateAvgDecimal(a => a.Amount, 4).AggregatesAsync());
            await Assert.ThrowsAsync<OverflowException>(
                () => InexactDecimalModel.GroupedAsync(pg, wide, g => g.AvgDecimal(a => a.Amount, 4)));
        }

        NpgsqlConnection.ClearAllPools();
    }
}
