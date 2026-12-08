// Provenance (ORML-386, FULL, round 1): reviewer-authored, placed unchanged except this line.
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

// ORML-386 round 1 (second opinion, F386-1). The old marker key is the text of node.From, but the ALTER resolves the
// table as SQLite resolves names (ASCII case folded). A rename that spells the source in another case than the marker
// renames the table and leaves the marker behind: the promised removal becomes a no-op, and a new table of the old
// name then inherits a marker that is not its own and loses its deleted_at.
public sealed class SqliteRenameMarkerCaseTests
{
    private const string Markers = "SELECT group_concat(object_key || '=' || marker, ';') "
        + "FROM (SELECT * FROM orm_object_markers ORDER BY object_key)";

    private static Task ApplyAsync(Scratch scratch, params Node[] nodes) =>
        MigrationRunner.ApplyAsync(scratch.Db.DataSource, scratch.Db.Provider, nodes);

    private static Task<string?> ColumnAsync(Scratch scratch, string table) => scratch.ScalarAsync(
        $"SELECT count(*) FROM pragma_table_info('{table}') WHERE name = 'deleted_at'");

    [Fact(DisplayName = "a rename whose source differs from the marker only in case still moves the marker, and the "
        + "removal for the new name then removes the column")]
    public async Task The_marker_follows_a_rename_spelled_in_another_case()
    {
        await using var scratch = await Scratch.OpenAsync("sqlite");
        await scratch.ExecuteAsync("CREATE TABLE \"Orders\"(id INTEGER)");
        await ApplyAsync(scratch, new SoftDeleteColumn("Orders", "0100_soft", false));
        Assert.Equal("column:Orders.deleted_at=0100_soft", await scratch.ScalarAsync(Markers));

        // The engine resolves "orders" to the table "Orders": the rename itself succeeds, no DbException.
        await ApplyAsync(scratch, new RenameTable("orders", "purchases"));

        Assert.Equal("column:purchases.deleted_at=0100_soft", await scratch.ScalarAsync(Markers));

        await ApplyAsync(scratch, new SoftDeleteColumn("purchases", "0100_soft", true));
        Assert.Equal("0", await ColumnAsync(scratch, "purchases"));
    }

    [Fact(DisplayName = "a table later created under the old name does not inherit the marker a case-mismatched "
        + "rename left behind: its own deleted_at survives")]
    public async Task The_old_name_does_not_inherit_the_left_marker()
    {
        await using var scratch = await Scratch.OpenAsync("sqlite");
        await scratch.ExecuteAsync("CREATE TABLE \"Orders\"(id INTEGER)");
        await ApplyAsync(scratch, new SoftDeleteColumn("Orders", "0100_soft", false));
        await ApplyAsync(scratch, new RenameTable("orders", "purchases"));

        await scratch.ExecuteAsync("CREATE TABLE \"Orders\"(id INTEGER, deleted_at TEXT)");

        await ApplyAsync(scratch, new SoftDeleteColumn("Orders", "0100_soft", true));

        Assert.Equal("1", await ColumnAsync(scratch, "Orders"));
        Assert.Equal("1", await ColumnAsync(scratch, "purchases"));
    }
}
