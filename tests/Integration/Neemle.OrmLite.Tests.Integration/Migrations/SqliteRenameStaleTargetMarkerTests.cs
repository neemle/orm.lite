// Provenance (ORML-386, FULL, round 2, ROUND-CAP): reviewer-authored, placed unchanged except this header and the Skip
// constant with its use. HELD (section 803.8) and allow-listed in tests/integration-rest-allowlist.txt: a rename adopts
// a stale marker left under the target name when the source has none (the fix also forgets the target key and
// contradicts TL AC2, an absent marker emits nothing: a design amendment). The redesign is owed by ORML-386 itself, by
// an owner decision; it is not a new item.
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

// ORML-386 round 2 (second opinion, F386-5). A rename emits nothing when the source holds no marker, so a marker
// left under the TARGET name by a table that no longer exists now describes the renamed table. The renamed table
// never had a library soft-delete column, yet the next SoftDeleteColumn(remove) for that version drops the
// deleted_at its own creator declared (src/Sqlite/SqliteMarkers.cs:52 and :60).
public sealed class SqliteRenameStaleTargetMarkerTests
{
    private const string Held =
        "HELD (section 803.8): ORML-386 owes the redesign (F386-5, ORML-386 FULL round 2, ROUND-CAP).";

    private const string Markers = "SELECT group_concat(object_key || '=' || marker, ';') "
        + "FROM (SELECT * FROM orm_object_markers ORDER BY object_key)";

    private static Task ApplyAsync(Scratch scratch, params Node[] nodes) =>
        MigrationRunner.ApplyAsync(scratch.Db.DataSource, scratch.Db.Provider, nodes);

    private static Task<string?> ColumnAsync(Scratch scratch, string table) => scratch.ScalarAsync(
        $"SELECT count(*) FROM pragma_table_info('{table}') WHERE name = 'deleted_at'");

    [Fact(
        Skip = Held,
        DisplayName = "a rename does not adopt the marker of a target name whose table is gone: the renamed "
        + "table keeps a deleted_at its own creator declared")]
    public async Task A_rename_does_not_adopt_the_stale_marker_of_the_target_name()
    {
        await using var scratch = await Scratch.OpenAsync("sqlite");
        await scratch.ExecuteAsync("CREATE TABLE u(id INTEGER)");
        await ApplyAsync(scratch, new SoftDeleteColumn("u", "0100_soft", false));

        // The table goes away outside the library (MigrationBuilder.Raw, or by hand): the marker survives it.
        await scratch.ExecuteAsync("DROP TABLE u");
        Assert.Equal("column:u.deleted_at=0100_soft", await scratch.ScalarAsync(Markers));

        // A different table with its OWN declared deleted_at and no marker of its own.
        await scratch.ExecuteAsync("CREATE TABLE s(id INTEGER, deleted_at TEXT)");
        await ApplyAsync(scratch, new RenameTable("s", "u"));

        Assert.Equal("", await scratch.ScalarAsync(Markers));

        await ApplyAsync(scratch, new SoftDeleteColumn("u", "0100_soft", true));
        Assert.Equal("1", await ColumnAsync(scratch, "u"));
    }
}
