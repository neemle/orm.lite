// §803 reviewer test of ORML-288 (FULL, round 2), admitted as written.
// Provenance: item ORML-288, pass FULL, round 2.
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.StoredObjects;

public sealed class OwnedNameNestedTests
{
    private static Node Nested(Node leaf)
    {
        Node node = leaf;
        for (var depth = 0; depth < 3; depth++) node = new Script(NodeList.Of(new[] { node }));
        return node;
    }

    [Fact(DisplayName = "SQLite refuses an owned history trigger drop nested three Scripts deep")]
    public void Sqlite_refuses_nested_owned_trigger_drop() =>
        Assert.Throws<LibraryOwnedObjectException>(() =>
            SqliteProvider.Instance.Planner.Validate([Nested(new DropTrigger("orders", "orm_history_orders_d"))]));

    [Fact(DisplayName = "PostgreSQL refuses an owned history trigger drop nested three Scripts deep")]
    public void Postgres_refuses_nested_owned_trigger_drop() =>
        Assert.Throws<LibraryOwnedObjectException>(() =>
            PostgresProvider.Instance.Planner.Validate([Nested(new DropTrigger("orders", "row_history_d"))]));

    [Fact(DisplayName = "PostgreSQL refuses the capture function drop nested three Scripts deep")]
    public void Postgres_refuses_nested_owned_function_drop() =>
        Assert.Throws<LibraryOwnedObjectException>(() =>
            PostgresProvider.Instance.Planner.Validate([Nested(new DropFunction("row_history_capture"))]));
}
