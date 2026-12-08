// Provenance (ORML-386, FULL, round 1): reviewer-authored, placed unchanged except this line.
using System.Data;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Sqlite;
using Neemle.OrmLite.Tests.Unit.Doubles;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// ORML-386 round 1 (F386-4). Attaching history to a table that carries no history trigger reads sqlite_schema at
// SqliteHistoryPlan.cs:33 (TableExistsAsync), again at :38 (ObjectsAsync) and a third time at :40 through the
// non-snapshot marker read, although the snapshot overload (SqliteCatalog.cs:64) exists.
public sealed class SqliteAttachHistorySchemaReadTests
{
    private static DataTable Schema() => FakeDatabase.Rows([new (string, object?)[]
        {
            ("type", "table"), ("name", "t"), ("tbl_name", "t"),
            ("sql", "CREATE TABLE \"t\" (\"id\" integer PRIMARY KEY, \"deleted_at\" text)"),
        }]);

    private static DataTable Columns() => FakeDatabase.Rows(
        [
            new (string, object?)[] { ("cid", 0L), ("name", "id"), ("type", "integer"), ("notnull", 0L),
                ("dflt_value", null), ("pk", 1L), ("hidden", 0L) },
            new (string, object?)[] { ("cid", 1L), ("name", "deleted_at"), ("type", "text"), ("notnull", 0L),
                ("dflt_value", null), ("pk", 0L), ("hidden", 0L) },
        ]);

    [Fact(DisplayName = "attaching history to a table with no history trigger reads sqlite_schema twice, not three "
        + "times: the marker read reuses the snapshot already held")]
    public async Task Attaching_history_reads_the_schema_twice()
    {
        var catalog = new RoutedCatalog(text =>
        {
            if (text.Contains("table_xinfo", StringComparison.Ordinal)) return Columns();
            return text.Contains("sqlite_schema", StringComparison.Ordinal) ? Schema() : null;
        });
        var install = RowHistoryDdl.Install([new RowHistoryTable("t", "id", "deleted_at", "", [])]);

        await using var connection = catalog.Connection();
        await using var unit = await SqliteProvider.Instance.Planner!
            .BeginUnitAsync(connection, [install], CancellationToken.None);
        await unit.PlanAsync(install, new RoutedCatalog.Transaction(connection), CancellationToken.None);

        Assert.Equal(2, catalog.Executed.Count(c => c.Contains("sqlite_schema", StringComparison.Ordinal)));
    }
}
