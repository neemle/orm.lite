// Provenance (ORML-386, FULL, round 2): reviewer-authored, placed unchanged except this line and one wrapped line.
using System.Data;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Sqlite;
using Neemle.OrmLite.Tests.Unit.Doubles;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// ORML-386 round 2 (second opinion, F386-11). SqliteHistoryPlan.cs:39 asks OwnedHistoryAsync for the history marker
// and discards the answer as _, and :41 reads the same key a second time. OwnedHistoryAsync reads the marker only
// when the table already carries orm_history_ triggers (SqliteHistoryPlan.cs:60), so the double read lands exactly
// on the reinstall path the round-1 snapshot change was meant to shorten. The round-1 test
// SqliteAttachHistorySchemaReadTests scripts a table with NO history trigger and cannot see it.
public sealed class SqliteAttachHistoryMarkerReadTests
{
    private const string Spec = "1:id:deleted_at::";

    private static DataTable Schema() => FakeDatabase.Rows(
        [
            new (string, object?)[] { ("type", "table"), ("name", "t"), ("tbl_name", "t"),
                ("sql", "CREATE TABLE \"t\" (\"id\" text PRIMARY KEY, \"deleted_at\" text)") },
            new (string, object?)[] { ("type", "table"), ("name", "orm_object_markers"),
                ("tbl_name", "orm_object_markers"),
                ("sql", "CREATE TABLE \"orm_object_markers\" (\"object_key\" text NOT NULL PRIMARY KEY, "
                    + "\"marker\" text NOT NULL)") },
            new (string, object?)[] { ("type", "trigger"), ("name", "orm_history_t_u"), ("tbl_name", "t"),
                ("sql", "CREATE TRIGGER \"orm_history_t_u\" AFTER UPDATE ON \"t\" BEGIN SELECT 1; END") },
            new (string, object?)[] { ("type", "trigger"), ("name", "orm_history_t_d"), ("tbl_name", "t"),
                ("sql", "CREATE TRIGGER \"orm_history_t_d\" AFTER DELETE ON \"t\" BEGIN SELECT 1; END") },
        ]);

    private static DataTable Columns() => FakeDatabase.Rows(
        [
            new (string, object?)[] { ("cid", 0L), ("name", "id"), ("type", "text"), ("notnull", 0L),
                ("dflt_value", null), ("pk", 1L), ("hidden", 0L) },
            new (string, object?)[] { ("cid", 1L), ("name", "deleted_at"), ("type", "text"), ("notnull", 0L),
                ("dflt_value", null), ("pk", 0L), ("hidden", 0L) },
        ]);

    private static RoutedCatalog Catalog() => new(text =>
    {
        if (text.Contains("sqlite_schema", StringComparison.Ordinal)) return Schema();
        if (text.Contains("table_xinfo", StringComparison.Ordinal)) return Columns();
        if (text.Contains("'history:t'", StringComparison.Ordinal)) return FakeDatabase.Rows([("marker", Spec)]);
        return null;
    });

    [Fact(DisplayName = "reinstalling the history of a table that already carries its history triggers reads the "
        + "history marker once, not twice")]
    public async Task Reinstalling_history_reads_the_marker_once()
    {
        var catalog = Catalog();
        var install = RowHistoryDdl.Install([new RowHistoryTable("t", "id", "deleted_at", "", [])]);

        await using var connection = catalog.Connection();
        await using var unit = await SqliteProvider.Instance.Planner!
            .BeginUnitAsync(connection, [install], CancellationToken.None);
        await unit.PlanAsync(install, new RoutedCatalog.Transaction(connection), CancellationToken.None);

        Assert.Equal(
            1, catalog.Executed.Count(c => c.Contains("FROM \"orm_object_markers\"", StringComparison.Ordinal)));
    }
}
