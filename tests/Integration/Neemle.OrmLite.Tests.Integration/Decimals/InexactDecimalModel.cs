using Neemle.OrmLite.Generated;
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Integration.Decimals;

[Table("agg_typed")]
public sealed class TypedAmount
{
    [Key] public long Id { get; set; }

    public long Bucket { get; set; }

    [Numeric(28, 2)] public decimal Amount { get; set; }
}

internal static class InexactDecimalModel
{
    internal const long WideSum = 1;
    internal const long WideAverage = 2;
    internal const long Small = 3;

    internal const string Named = "System.Decimal cannot hold exactly, so it is not rounded";

    private sealed class Tables : Migration
    {
        public override void Up(MigrationBuilder b) => b
            .CreateTable("agg_typed", t => t.Column("id", ColumnType.Int64, false, true)
                .Column("bucket", ColumnType.Int64, false, false)
                .DecimalColumn("amount", 28, 2))
            .InsertData("agg_typed", ["id", "bucket", "amount"], Rows());

        private static object?[][] Rows()
        {
            var values = Enumerable.Repeat((WideSum, 99999999999999999999999999.99m), 8)
                .Concat(Enumerable.Repeat((WideAverage, 99999999999999999999999999m), 2))
                .Append((WideAverage, 99999999999999999999999998m))
                .Append((Small, 1.50m))
                .Append((Small, 2.25m));
            return [.. values.Select((row, i) => new object?[] { i + 1L, row.Item1, row.Item2 })];
        }
    }

    internal static readonly MigrationContribution Contribution =
        MigrationContribution.For<Tables>("0001_agg_typed", Reversibility.Reversible, overridesDown: false);

    internal static Query<TypedAmount> Bucket(OrmContext db, long bucket) =>
        TypedAmountOrm.Query(db).Where(a => a.Bucket == bucket);

    internal static async Task<TValue> GroupedAsync<TValue>(
        OrmContext db, long bucket, Func<Grouping<TypedAmount, long>, AggregateRef<TValue>> term)
    {
        var grouping = Bucket(db, bucket).GroupBy(a => a.Bucket);
        var asked = term(grouping);
        return (await grouping.ToListAsync()).Single().Get(asked);
    }
}
