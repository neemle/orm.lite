using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.Sequences;

public sealed class SqliteNextValueSqlTests
{
    private const string Draw =
        "UPDATE \"orm_sequences\" SET \"last\" = coalesce(\"last\", \"start\") + \"increment\" * ( @p0 "
        + "- (\"last\" IS NULL)) WHERE \"name\" = @p1 AND ((\"increment\" > 0 AND ( @p0 "
        + "- (\"last\" IS NULL)) <= 9223372036854775807 / \"increment\" AND coalesce(\"last\", \"start\") <= "
        + "9223372036854775807 - \"increment\" * ( @p0 - (\"last\" IS NULL))) OR (\"increment\" < 0 AND ( @p0 "
        + "- (\"last\" IS NULL)) <= -9223372036854775808 / \"increment\" AND coalesce(\"last\", \"start\") >= "
        + "-9223372036854775808 - \"increment\" * ( @p0 - (\"last\" IS NULL)))) RETURNING \"last\", \"increment\"";

    [Theory(DisplayName = "ORML-611 a SQLite draw is one guarded update that reserves the whole count")]
    [InlineData(1)]
    [InlineData(3)]
    public void A_draw_is_one_update(int count)
    {
        var written = SqliteProvider.Instance.CreateSerializer().Serialize(new NextValue("Order Nos", count));

        Assert.Equal(Draw, written.Text);
        Assert.Equal(
            new[] { ("p0", (object?)count), ("p1", (object?)"Order Nos") },
            written.Parameters.Select(parameter => (parameter.Name, parameter.Value)).Distinct());
    }

    [Theory(DisplayName = "ORML-611 a reserved range is read back in draw order, ending at the last value")]
    [InlineData(10, 5, 1, new[] { 10L })]
    [InlineData(20, 5, 3, new[] { 10L, 15L, 20L })]
    [InlineData(-20, -5, 3, new[] { -10L, -15L, -20L })]
    [InlineData(long.MaxValue, 1, 2, new[] { long.MaxValue - 1, long.MaxValue })]
    [InlineData(long.MinValue, -1, 2, new[] { long.MinValue + 1, long.MinValue })]
    public void A_reserved_range_expands(long last, long increment, int count, long[] expected)
    {
        Assert.Equal(expected, SequenceStatements.Expanded(last, increment, count));
    }
}
