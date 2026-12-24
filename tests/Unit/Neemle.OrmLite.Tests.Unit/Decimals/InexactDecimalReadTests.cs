using System.Data;
using System.Data.Common;
using System.Globalization;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Neemle.OrmLite.Tests.Unit.Fakes;

namespace Neemle.OrmLite.Tests.Unit.Decimals;

public sealed class InexactDecimalReadTests
{
    private sealed record Money(decimal Amount);

    private sealed record FineMoney(decimal Amount);

    private sealed record FineTotal(decimal Total);

    private const string Named = "System.Decimal cannot hold exactly, so it is not rounded";

    public static TheoryData<string> Inexact => new()
    {
        "799999999999999999999999999.92",
        "99999999999999999999999998.6667",
        "-99999999999999999999999998.6667",
        "0.123456789012345678901234567891",
        "-0.00000000000000000000000000001",
        "79228162514264337593543950336",
        "-79228162514264337593543950336",
    };

    public static TheoryData<string, string> Exact => new()
    {
        { "79228162514264337593543950335", "79228162514264337593543950335" },
        { "-79228162514264337593543950335", "-79228162514264337593543950335" },
        { "100.0000000000000000000000000000", "100" },
        { "-0.00", "0" },
        { "+007.50", "7.50" },
        { "-.5", "-0.5" },
        { "5.", "5" },
        { "100", "100" },
    };

    private static decimal Number(string text) => decimal.Parse(text, CultureInfo.InvariantCulture);

    private static DbDataReader RowOf(Type type, object value)
    {
        var table = new DataTable();
        table.Columns.Add("value", type);
        table.Rows.Add(value);
        var reader = table.CreateDataReader();
        Assert.True(reader.Read());
        return reader;
    }

    private static async Task<object?[]> AggregatesAsync(string answer)
    {
        OrmMeta.Register<Money>(EntityDescriptor.Of(typeof(Money).FullName!, "inexact_money", true)
            .Property("Amount", "amount", ColumnType.Decimal, false, false, 28, 2));
        var source = new RecordingDataSource { Reading = _ => [answer] };
        await using var db = new OrmContext(source, SqliteProvider.Instance);
        return await new Query<Money>(db, _ => new Money(0m)).AggregateSum(m => m.Amount).AggregatesAsync();
    }

    [Theory(DisplayName = "ORML-527 AC7 a decimal text that a decimal would round or overflow is refused by name")]
    [MemberData(nameof(Inexact))]
    public void An_inexact_text_is_refused(string text)
    {
        var refusal = Assert.Throws<OverflowException>(() => ScalarValue.ExactDecimalText(text));

        Assert.Contains(Named, refusal.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(text, refusal.Message, StringComparison.Ordinal);
        Assert.Throws<InvalidCastException>(() => ScalarValue.To<decimal>(text, "t", "c"));
        Assert.Throws<InvalidCastException>(() => ScalarValue.To<decimal?>(text, "t", "c"));
    }

    [Theory(DisplayName = "ORML-527 AC7 a decimal text that a decimal holds exactly is read, however it is spelled")]
    [MemberData(nameof(Exact))]
    public void An_exact_text_is_read(string text, string value)
    {
        Assert.Equal(text, ScalarValue.ExactDecimalText(text));
        Assert.Equal(Number(value), ScalarValue.To<decimal>(text, "t", "c"));
    }

    [Fact(DisplayName = "ORML-527 AC7 a text that is no number is left to the reader that refused it before")]
    public async Task A_text_that_is_no_number_is_not_called_inexact()
    {
        Assert.Equal("abc", ScalarValue.ExactDecimalText("abc"));
        await Assert.ThrowsAsync<FormatException>(() => AggregatesAsync("abc"));
    }

    [Fact(DisplayName = "ORML-527 AC7 AggregatesAsync refuses an inexact sum and reads an exact one")]
    public async Task The_aggregate_row_is_never_rounded()
    {
        var refusal = await Assert.ThrowsAsync<OverflowException>(
            () => AggregatesAsync("799999999999999999999999999.92"));

        Assert.Contains(Named, refusal.Message, StringComparison.Ordinal);
        Assert.Equal([3.75m], await AggregatesAsync("3.75"));
    }

    [Fact(DisplayName = "ORML-527 AC7 a grouped read into decimal or decimal? refuses an inexact text")]
    public void A_grouped_decimal_read_is_never_rounded()
    {
        const string wide = "799999999999999999999999999.92";

        foreach (var read in new Action[]
                 {
                     () => GroupValue.Read<decimal>(RowOf(typeof(string), wide), 0),
                     () => GroupValue.Read<decimal?>(RowOf(typeof(string), wide), 0),
                 })
            Assert.Contains(Named, Assert.Throws<OverflowException>(read).Message, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "ORML-527 AC6 PostgreSQL trims the zeros of a decimal average above scale 2 and nothing else")]
    [InlineData(AggregateFn.DecimalAvg, 0, false)]
    [InlineData(AggregateFn.DecimalAvg, 2, false)]
    [InlineData(AggregateFn.DecimalAvg, 3, true)]
    [InlineData(AggregateFn.DecimalAvg, 28, true)]
    [InlineData(AggregateFn.DecimalMax, 3, false)]
    public void The_postgres_average_is_trimmed_above_scale_two(AggregateFn function, int scale, bool trimmed)
    {
        var select = new Select([new Aggregate(function, new ColumnRef("x"), scale)], new TableRef("t"));

        var text = new PostgresSerializer().Serialize(select).Text;

        Assert.Equal(trimmed, text.Contains("trim_scale(round(", StringComparison.Ordinal));
    }

    [Theory(DisplayName = "ORML-527 AC7 PostgreSQL trims the zeros of a decimal sum over a column above scale 4 only")]
    [InlineData(AggregateFn.DecimalSumOrZero, 4, false)]
    [InlineData(AggregateFn.DecimalSumOrZero, 5, true)]
    [InlineData(AggregateFn.DecimalSumOrZero, 28, true)]
    [InlineData(AggregateFn.SumOrZero, 8, false)]
    public void The_postgres_sum_is_trimmed_above_scale_four(AggregateFn function, int scale, bool trimmed)
    {
        var select = new Select([new Aggregate(function, new ColumnRef("x"), scale)], new TableRef("t"));

        var text = new PostgresSerializer().Serialize(select).Text;

        Assert.Equal(trimmed, text.Contains("trim_scale(COALESCE(SUM(", StringComparison.Ordinal));
    }

    [Fact(DisplayName = "ORML-527 AC7 every sum of a decimal column knows the declared scale of the column")]
    public void Every_decimal_sum_carries_the_column_scale()
    {
        OrmMeta.Register<FineMoney>(EntityDescriptor.Of(typeof(FineMoney).FullName!, "fine_money", true)
            .Property("Amount", "amount", ColumnType.Decimal, false, false, 28, 8));
        OrmMeta.Register<FineTotal>("fine_totals", _ => "total", ["total"]);
        var db = new OrmContext(new RecordingDataSource(), PostgresProvider.Instance);
        Query<FineMoney> Fine() => new(db, _ => new FineMoney(0m));
        var grouping = Fine().GroupBy(m => m.Amount);
        grouping.Sum<decimal>(m => m.Amount);
        var view = Fine().AsView<FineTotal>(c => c.Sum(v => v.Total, m => m.Amount));

        string[] statements =
        [
            Fine().AggregateSum(m => m.Amount).RenderAggregates(),
            grouping.RenderSelect(),
            new PostgresSerializer().Serialize(view.Query).Text,
        ];

        Assert.All(statements, text => Assert.Contains("trim_scale(COALESCE(SUM(", text, StringComparison.Ordinal));
    }

    [Fact(DisplayName = "ORML-527 AC7 a grouped read as text, and of a value that is no text, is untouched")]
    public void Other_grouped_reads_are_untouched()
    {
        const string wide = "799999999999999999999999999.92";

        Assert.Equal(wide, GroupValue.Read<string>(RowOf(typeof(string), wide), 0));
        Assert.Equal(1.5m, GroupValue.Read<decimal>(RowOf(typeof(decimal), 1.5m), 0));
        Assert.Equal(1.5m, GroupValue.Read<decimal?>(RowOf(typeof(decimal), 1.5m), 0));
        Assert.Null(GroupValue.Read<decimal?>(RowOf(typeof(string), DBNull.Value), 0));
    }
}
