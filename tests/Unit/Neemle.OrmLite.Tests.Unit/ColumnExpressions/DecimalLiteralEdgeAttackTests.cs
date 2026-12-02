// Provenance (section 803.8): ORML-280, FULL, round 2. Reviewer-authored source, placed unchanged except for this header line.
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.ColumnExpressions;

public sealed class DecimalLiteralEdgeAttackTests
{
    public static TheoryData<decimal> Edges() => new()
    {
        decimal.MinValue,
        decimal.MaxValue,
        0.0000000000000000000000000001m,
        -0.0m,
        1.0000m,
        -1m,
    };

    [Theory(DisplayName = "ATTACK-3 decimal edge literals are plain digits on PostgreSQL and never fuse with the less-than operator")]
    [MemberData(nameof(Edges))]
    public void Edge_decimal_renders_as_plain_digits(decimal value)
    {
        var predicate = ColumnPredicate.Less(ColumnValue.Column("a"), ColumnValue.Decimal(value));

        var pg = PostgresProvider.Instance.CreateSerializer().Fragment(predicate.ToNode());
        Assert.DoesNotContain("<-", pg, StringComparison.Ordinal);
        Assert.Matches(@"^""a"" < -?[0-9.]+$", pg);

        var lite = SqliteProvider.Instance.CreateSerializer().Fragment(predicate.ToNode());
        Assert.Matches(@"^CAST\(""a"" AS text\) COLLATE orm_decimal < '-?[0-9.]+'$", lite);
    }
}
