// Provenance (section 803.8): ORML-280, LIGHT predictions closed by the FULL pass (round 2). Written by the lane that runs the pass.
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.ColumnExpressions;

public sealed class AttackLightPredictionTests
{
    [Fact(DisplayName = "ATTACK L-1 a pair of decimal literals is written numerically on SQLite, which the recorded design does not say")]
    public void A_pair_of_decimal_literals_is_ordered_numerically()
    {
        var text = SqliteProvider.Instance.CreateSerializer().Fragment(
            ColumnPredicate.Less(ColumnValue.Decimal(10m), ColumnValue.Decimal(9m)).ToNode());
        Assert.Equal("'10' COLLATE orm_decimal < '9'", text);
        Assert.True(SqliteDecimal.Compare("10", "9") > 0);
    }

    [Fact(DisplayName = "ATTACK L-5 an index condition that ToNode writes silently is refused by the implicit conversion")]
    public void The_conversion_throws_where_ToNode_does_not()
    {
        var condition = IndexCondition.Null(string.Empty);
        Assert.NotNull(condition.ToNode());
        Assert.Throws<ArgumentException>(() => { ColumnPredicate p = condition; GC.KeepAlive(p); });
    }

    [Fact(DisplayName = "ATTACK L-6 a text function of a decimal literal builds, the engine's error stands only on PostgreSQL")]
    public void Length_of_a_decimal_literal_builds_and_renders_as_text_on_sqlite()
    {
        var predicate = ColumnPredicate.Equal(ColumnValue.Length(ColumnValue.Decimal(1.5m)), ColumnValue.Integer(3));
        var pg = PostgresProvider.Instance.CreateSerializer().Fragment(predicate.ToNode());
        var lite = SqliteProvider.Instance.CreateSerializer().Fragment(predicate.ToNode());
        Assert.Contains("length(1.5)", pg, StringComparison.Ordinal);
        Assert.Contains("'1.5'", lite, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "ATTACK L-7 numeric-looking text is ordered by value, not by the ordinal fallback the documentation names")]
    public void Numeric_looking_text_is_not_ordinal()
    {
        Assert.True(SqliteDecimal.Compare("12", "5") > 0);
        Assert.True(string.CompareOrdinal("12", "5") < 0);
    }
}
