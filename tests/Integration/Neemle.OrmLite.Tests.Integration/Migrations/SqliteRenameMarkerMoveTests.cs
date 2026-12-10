using System.Data.Common;
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

// ORML-386 on a real SQLite file. The property: the markers the library keeps under the name of a table
// (column:<table>.deleted_at) belong to the table, so a RenameTable moves them in the same unit
// as the rename (and a rolled-back unit moves nothing), and the derived Down moves them back; a marker keyed by an
// index or a view name is not a table's.
public sealed class SqliteRenameMarkerMoveTests
{
    private const string Markers = "SELECT group_concat(object_key || '=' || marker, ';') "
        + "FROM (SELECT * FROM orm_object_markers ORDER BY object_key)";

    private static Task ApplyAsync(Scratch scratch, params Node[] nodes) =>
        MigrationRunner.ApplyAsync(scratch.Db.DataSource, scratch.Db.Provider, nodes);

    private static async Task<Scratch> SoftAsync(params string[] tables)
    {
        var scratch = await Scratch.OpenAsync("sqlite");
        foreach (var table in tables)
        {
            await scratch.ExecuteAsync($"CREATE TABLE {table}(id INTEGER)");
            await ApplyAsync(scratch, new SoftDeleteColumn(table, "0100_soft", false));
        }
        return scratch;
    }

    private static Task<string?> DeletedAtAsync(Scratch scratch, string table) => scratch.ScalarAsync(
        $"SELECT count(*) FROM pragma_table_info('{table}') WHERE name = 'deleted_at'");

    [Fact(DisplayName = "the soft-delete marker follows a renamed table, so removing the column for the new name "
        + "removes it and leaves no marker behind")]
    public async Task The_soft_delete_marker_follows_the_table()
    {
        await using var scratch = await SoftAsync("t");
        Assert.Equal("column:t.deleted_at=0100_soft", await scratch.ScalarAsync(Markers));

        await ApplyAsync(scratch, new RenameTable("t", "u"));

        Assert.Equal("column:u.deleted_at=0100_soft", await scratch.ScalarAsync(Markers));
        await ApplyAsync(scratch, new SoftDeleteColumn("u", "0100_soft", true));
        Assert.Equal("0", await DeletedAtAsync(scratch, "u"));
        Assert.Equal("", await scratch.ScalarAsync(Markers));
    }

    [Fact(DisplayName = "a marker already under the new name is replaced, a marker of another table and a marker keyed "
        + "by an index or a view of the old name stay where they are")]
    public async Task Only_the_table_keys_move_and_the_new_key_is_replaced()
    {
        await using var scratch = await SoftAsync("t", "other");
        await scratch.ExecuteAsync(
            "INSERT INTO orm_object_markers (object_key, marker) VALUES "
            + "('column:u.deleted_at', 'stale'), ('index:t', 'ix'), ('view:t', 'vw')");

        await ApplyAsync(scratch, new RenameTable("t", "u"));

        Assert.Equal(
            "column:other.deleted_at=0100_soft;column:u.deleted_at=0100_soft;index:t=ix;view:t=vw",
            await scratch.ScalarAsync(Markers));
    }

    [Fact(DisplayName = "the new key is spelled as the node states the new name")]
    public async Task The_new_key_keeps_the_spelling_of_the_node()
    {
        await using var scratch = await SoftAsync("t");

        await ApplyAsync(scratch, new RenameTable("t", "Un"));

        Assert.Equal("column:Un.deleted_at=0100_soft", await scratch.ScalarAsync(Markers));
    }

    [Fact(DisplayName = "the derived Down of a rename moves the marker back, and the version's removal then works "
        + "under the old name")]
    public async Task The_derived_down_moves_the_marker_back()
    {
        await using var scratch = await SoftAsync("t");
        var rename = MigrationContribution.Of("0100_rename", Reversibility.Reversible, [new RenameTable("t", "u")]);

        await MigrationRunner.RunAsync(scratch.Db.DataSource, scratch.Db.Provider, [rename]);
        Assert.Equal("column:u.deleted_at=0100_soft", await scratch.ScalarAsync(Markers));
        await MigrationRunner.RevertAsync(scratch.Db.DataSource, scratch.Db.Provider, rename);

        Assert.Equal("column:t.deleted_at=0100_soft", await scratch.ScalarAsync(Markers));
        await ApplyAsync(scratch, new SoftDeleteColumn("t", "0100_soft", true));
        Assert.Equal("0", await DeletedAtAsync(scratch, "t"));
    }

    [Theory(DisplayName = "an engine error after a rename rolls the unit back with its markers: every marker row is "
        + "as it was")]
    [InlineData("missing", "y")]
    [InlineData("t", "x")]
    [InlineData("staging", "staging")]
    public async Task A_rolled_back_unit_moves_no_marker(string from, string to)
    {
        await using var scratch = await SoftAsync("t", "x");
        var before = await scratch.ScalarAsync(Markers);
        var version = MigrationContribution.Of(
            "0200_fails", Reversibility.Reversible, [new RenameTable("t", "staging"), new RenameTable(from, to)]);

        await Assert.ThrowsAnyAsync<DbException>(
            () => MigrationRunner.RunAsync(scratch.Db.DataSource, scratch.Db.Provider, [version]));

        Assert.Equal("column:t.deleted_at=0100_soft;column:x.deleted_at=0100_soft", before);
        Assert.Equal(before, await scratch.ScalarAsync(Markers));
        Assert.Equal("1", await scratch.ScalarAsync(
            "SELECT count(*) FROM sqlite_master WHERE type = 'table' AND name = 't'"));
    }
}
