// §803 reviewer test of ORML-288 (FULL, round 2), admitted as written; the only edit is this header.
// Provenance: item ORML-288, pass FULL, round 2.
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.StoredObjects;

public sealed class SqliteOwnedNameFoldingTests
{
    [Theory(DisplayName = "a name SQLite does not fold onto the owned history pair is not refused by the SQLite planner")]
    [InlineData("orm_hıstory_orders_u")]
    [InlineData("orm_hiſtory_orders_u")]
    [InlineData("orm_history_orders_u ")]
    [InlineData("orm_history_orders_u​")]
    public void Names_outside_the_fold_are_not_refused(string name) =>
        Assert.Null(Record.Exception(() =>
            SqliteProvider.Instance.Planner.Validate([new DropTrigger("orders", name)])));
}
