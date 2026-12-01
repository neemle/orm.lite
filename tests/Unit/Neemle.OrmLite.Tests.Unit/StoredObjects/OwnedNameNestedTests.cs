// §803 reviewer test of ORML-288 (FULL, round 2), admitted as written; the only edits are this header and the Skip.
// Provenance: item ORML-288, pass FULL, round 2. HELD (§803.8): ORML-408 owes the two PostgreSQL cases, allow-listed in tests/unit-allowlist.txt; the SQLite case passes.
// Witness: a Script nested in a Script on PostgreSQL gives NotSupportedException (must be lowered) from DdlCompiler.Compile, before the owned-name check.
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.StoredObjects;

public sealed class OwnedNameNestedTests
{
    private const string Held = "HELD (§803.8): ORML-408 owes an owned-name refusal on PostgreSQL that is reached before a nested Script fails to lower.";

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

    [Fact(Skip = Held, DisplayName = "PostgreSQL refuses an owned history trigger drop nested three Scripts deep")]
    public void Postgres_refuses_nested_owned_trigger_drop() =>
        Assert.Throws<LibraryOwnedObjectException>(() =>
            PostgresProvider.Instance.Planner.Validate([Nested(new DropTrigger("orders", "row_history_d"))]));

    [Fact(Skip = Held, DisplayName = "PostgreSQL refuses the capture function drop nested three Scripts deep")]
    public void Postgres_refuses_nested_owned_function_drop() =>
        Assert.Throws<LibraryOwnedObjectException>(() =>
            PostgresProvider.Instance.Planner.Validate([Nested(new DropFunction("row_history_capture"))]));
}
