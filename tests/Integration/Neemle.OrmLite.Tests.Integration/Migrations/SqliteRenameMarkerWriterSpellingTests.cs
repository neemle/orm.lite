// Provenance (ORML-386, FULL, round 2, ROUND-CAP): reviewer-authored, placed unchanged except this header and the Skip
// constant with its use. HELD (section 803.8) and allow-listed in tests/integration-rest-allowlist.txt: a marker
// written under a spelling of the table that neither the rename nor the catalogue holds is not moved (it needs a
// folded, ASCII case-insensitive marker key shared by every marker consumer: a design amendment of ADR a4b0ba86
// D-L2). The redesign is owed by ORML-386 itself, by an owner decision; it is not a new item.
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

// ORML-386 round 2 (second opinion, F386-9). The rename probes the marker key under the spelling of node.From and
// under the stored spelling of the table, but the marker was written by the operation that created it under THAT
// spelling (src/Sqlite/SqliteMarkers.cs:44 SoftColumnKey(node.Table)). A third spelling is never probed and the
// marker is matched case-sensitively (src/Sqlite/SqliteCatalog.cs:70): the rename leaves it, the promised removal
// for the new name applies no statement at all (src/Sqlite/SqliteMarkers.cs:52), and the left marker then governs
// any table later created under that spelling.
public sealed class SqliteRenameMarkerWriterSpellingTests
{
    private const string Held =
        "HELD (section 803.8): ORML-386 owes the redesign (F386-9, ORML-386 FULL round 2, ROUND-CAP).";

    private const string Markers = "SELECT group_concat(object_key || '=' || marker, ';') "
        + "FROM (SELECT * FROM orm_object_markers ORDER BY object_key)";

    private static Task ApplyAsync(Scratch scratch, params Node[] nodes) =>
        MigrationRunner.ApplyAsync(scratch.Db.DataSource, scratch.Db.Provider, nodes);

    private static Task<string?> ColumnAsync(Scratch scratch, string table) => scratch.ScalarAsync(
        $"SELECT count(*) FROM pragma_table_info('{table}') WHERE name = 'deleted_at'");

    [Fact(
        Skip = Held,
        DisplayName = "a marker written under the spelling of its own operation still follows a rename written "
        + "with the stored name of the table, and the removal for the new name then removes the column")]
    public async Task The_marker_written_under_a_third_spelling_still_follows_the_table()
    {
        await using var scratch = await Scratch.OpenAsync("sqlite");
        await scratch.ExecuteAsync("CREATE TABLE orders(id INTEGER)");

        // The engine resolves the name case-folded, so the column lands on the table stored as "orders" while the
        // marker is keyed by the text of this node.
        await ApplyAsync(scratch, new SoftDeleteColumn("Orders", "0100_soft", false));
        Assert.Equal("column:Orders.deleted_at=0100_soft", await scratch.ScalarAsync(Markers));

        // node.From is the stored spelling here, so the probe tries column:orders.deleted_at and nothing else.
        await ApplyAsync(scratch, new RenameTable("orders", "purchases"));

        Assert.Equal("column:purchases.deleted_at=0100_soft", await scratch.ScalarAsync(Markers));

        await ApplyAsync(scratch, new SoftDeleteColumn("purchases", "0100_soft", true));
        Assert.Equal("0", await ColumnAsync(scratch, "purchases"));
    }
}
