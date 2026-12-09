using static Neemle.OrmLite.Tests.Integration.Decimals.InexactDecimalModel;
using static Neemle.OrmLite.Tests.Integration.Decimals.SqliteDecimalSql;

namespace Neemle.OrmLite.Tests.Integration.Decimals;

public sealed class SqliteInexactDecimalReadTests
{
    private static async Task<(OrmContext Db, SqliteFiles Files)> SeededAsync()
    {
        var (db, files) = await OpenDatabaseAsync();
        await MigrationRunner.RunAsync(db.DataSource, db.Provider, [Contribution]);
        return (db, files);
    }

    private static async Task RefusedAsync(Func<Task> read)
    {
        var refusal = await Assert.ThrowsAsync<OverflowException>(read);
        Assert.Contains(Named, refusal.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "ORML-527 AC7 SQLite: AggregatesAsync and GroupBy refuse an inexact sum or average")]
    public async Task Typed_library_reads_refuse_what_a_decimal_cannot_hold()
    {
        var (db, files) = await SeededAsync();
        using (files)
        await using (db)
        {
            await RefusedAsync(() => Bucket(db, WideSum).AggregateSum(a => a.Amount).AggregatesAsync());
            await RefusedAsync(() => Bucket(db, WideAverage).AggregateAvgDecimal(a => a.Amount, 4).AggregatesAsync());
            await RefusedAsync(() => GroupedAsync(db, WideSum, g => g.Sum<decimal>(a => a.Amount)));
            await RefusedAsync(() => GroupedAsync(db, WideSum, g => g.Sum<decimal?>(a => a.Amount)));
            await RefusedAsync(() => GroupedAsync(db, WideAverage, g => g.AvgDecimal(a => a.Amount, 4)));
        }
    }

    [Fact(DisplayName = "ORML-527 AC7 SQLite: ScalarAsync<decimal> refuses the text of an inexact sum")]
    public async Task A_scalar_read_refuses_the_text()
    {
        var (db, files) = await SeededAsync();
        using (files)
        await using (db)
        {
            var wide = Bucket(db, WideSum).AggregateSum(a => a.Amount).CompileAggregates();
            var small = Bucket(db, Small).AggregateSum(a => a.Amount).CompileAggregates();

            await Assert.ThrowsAsync<InvalidCastException>(() => db.ScalarAsync<decimal>(wide));
            Assert.Equal("799999999999999999999999999.92", await db.ScalarAsync<string>(wide));
            Assert.Equal(3.75m, await db.ScalarAsync<decimal>(small));
        }
    }

    [Fact(DisplayName = "ORML-527 AC7 SQLite: the text read stays exact and a value that fits is read as before")]
    public async Task The_text_read_and_the_values_that_fit_are_read()
    {
        var (db, files) = await SeededAsync();
        using (files)
        await using (db)
        {
            Assert.Equal(
                "799999999999999999999999999.92",
                await GroupedAsync(db, WideSum, g => g.Sum<string>(a => a.Amount)));
            Assert.Equal(
                299999999999999999999999996m,
                await GroupedAsync(db, WideAverage, g => g.Sum<decimal>(a => a.Amount)));
            Assert.Equal(3.75m, await GroupedAsync(db, Small, g => g.Sum<decimal?>(a => a.Amount)));
            Assert.Equal(1.875m, await GroupedAsync(db, Small, g => g.AvgDecimal(a => a.Amount, 4)));
            Assert.Equal([3.75m], await Bucket(db, Small).AggregateSum(a => a.Amount).AggregatesAsync());
        }
    }
}
