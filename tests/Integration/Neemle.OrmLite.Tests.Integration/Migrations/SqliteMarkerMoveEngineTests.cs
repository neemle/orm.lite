using System.Data.Common;
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

// ORML-386 (ADR a4b0ba86 D-M) on a real SQLite file. The property: a marker keyed by an object's name follows the
// object through RenameColumn and RenameTable, whichever spelling the writer used (the engine's own ASCII fold decides
// which row is meant, the newest wins and every fold-equal row goes), a marker under the target name that no object
// owns is forgotten, a key that another table could own is never moved, and a failing unit moves none.
public sealed class SqliteMarkerMoveEngineTests
{
    private const string Soft = "0100_soft";

    private const string Markers = "SELECT group_concat(object_key || '=' || marker, ';') "
        + "FROM (SELECT * FROM orm_object_markers ORDER BY object_key)";

    private static Task ApplyAsync(Scratch scratch, params Node[] nodes) =>
        MigrationRunner.ApplyAsync(scratch.Db.DataSource, scratch.Db.Provider, nodes);

    private static async Task<Scratch> SoftAsync(params string[] tables)
    {
        var scratch = await Scratch.OpenAsync("sqlite");
        foreach (var table in tables)
        {
            await scratch.ExecuteAsync($"CREATE TABLE \"{table}\"(id INTEGER)");
            await ApplyAsync(scratch, new SoftDeleteColumn(table, Soft, false));
        }
        return scratch;
    }

    private static Task<string?> HasColumnAsync(Scratch scratch, string table, string column) => scratch.ScalarAsync(
        $"SELECT count(*) FROM pragma_table_info('{table}') WHERE name = '{column}'");

    [Fact(DisplayName = "a soft-delete column renamed away from deleted_at takes its marker along, DropColumn of the new "
        + "name then removes the marker, and the removal for the old name is a no-op")]
    public async Task The_marker_follows_a_renamed_soft_column_and_drop_column_cleans()
    {
        await using var scratch = await SoftAsync("t");

        await ApplyAsync(scratch, new RenameColumn("t", "deleted_at", "gone_at"));
        Assert.Equal($"column:t.gone_at={Soft}", await scratch.ScalarAsync(Markers));
        await ApplyAsync(scratch, new SoftDeleteColumn("t", Soft, true));
        Assert.Equal("1", await HasColumnAsync(scratch, "t", "gone_at"));

        await ApplyAsync(scratch, new DropColumn("t", "gone_at", false));

        Assert.Equal("", await scratch.ScalarAsync(Markers));
        Assert.Equal("0", await HasColumnAsync(scratch, "t", "gone_at"));
    }

    [Fact(DisplayName = "a user column later named deleted_at survives the removal of the version whose soft column "
        + "was renamed away")]
    public async Task A_user_column_named_deleted_at_survives_the_removal()
    {
        await using var scratch = await SoftAsync("t");
        await ApplyAsync(scratch, new RenameColumn("t", "deleted_at", "gone_at"));
        await ApplyAsync(scratch, new AddColumn("t", new ColumnDef("deleted_at", new TypeRef(ColumnType.Text), false), false));

        await ApplyAsync(scratch, new SoftDeleteColumn("t", Soft, true));

        Assert.Equal("1", await HasColumnAsync(scratch, "t", "deleted_at"));
        Assert.Equal($"column:t.gone_at={Soft}", await scratch.ScalarAsync(Markers));
    }

    [Fact(DisplayName = "the derived Down of a column rename moves the marker back")]
    public async Task The_derived_down_of_a_column_rename_moves_the_marker_back()
    {
        await using var scratch = await SoftAsync("t");
        var rename = MigrationContribution.Of(
            "0200_rename", Reversibility.Reversible, [new RenameColumn("t", "deleted_at", "gone_at")]);

        await MigrationRunner.RunAsync(scratch.Db.DataSource, scratch.Db.Provider, [rename]);
        Assert.Equal($"column:t.gone_at={Soft}", await scratch.ScalarAsync(Markers));
        await MigrationRunner.RevertAsync(scratch.Db.DataSource, scratch.Db.Provider, rename);

        Assert.Equal($"column:t.deleted_at={Soft}", await scratch.ScalarAsync(Markers));
    }

    [Fact(DisplayName = "the soft column of a history table renamed: the history specification follows and the column "
        + "marker moves, in one unit, with the triggers regenerated")]
    public async Task A_history_tables_soft_column_rename_moves_both_markers()
    {
        await using var scratch = await SoftAsync("t");
        await scratch.ExecuteAsync("ALTER TABLE t ADD COLUMN k TEXT");
        await ApplyAsync(scratch, RowHistoryDdl.Install([new RowHistoryTable("t", "k", "deleted_at", "", [])]));
        Assert.Equal("2", await scratch.ScalarAsync(
            "SELECT count(*) FROM sqlite_master WHERE type = 'trigger' AND tbl_name = 't'"));

        await ApplyAsync(scratch, new RenameColumn("t", "deleted_at", "gone_at"));

        Assert.Equal($"column:t.gone_at={Soft};history:t=1:k:gone_at::", await scratch.ScalarAsync(Markers));
        Assert.Equal("2", await scratch.ScalarAsync(
            "SELECT count(*) FROM sqlite_master WHERE type = 'trigger' AND tbl_name = 't'"));
    }

    [Fact(DisplayName = "an engine error after a column rename rolls the unit back with its markers")]
    public async Task A_failing_unit_moves_no_column_marker()
    {
        await using var scratch = await SoftAsync("t");
        var before = await scratch.ScalarAsync(Markers);
        var version = MigrationContribution.Of(
            "0200_fails", Reversibility.Reversible,
            [new RenameColumn("t", "deleted_at", "gone_at"), new RenameColumn("t", "missing", "other")]);

        await Assert.ThrowsAnyAsync<DbException>(
            () => MigrationRunner.RunAsync(scratch.Db.DataSource, scratch.Db.Provider, [version]));

        Assert.Equal(before, await scratch.ScalarAsync(Markers));
        Assert.Equal("1", await HasColumnAsync(scratch, "t", "deleted_at"));
    }

    [Fact(DisplayName = "a column rename forgets a stale marker of the target column name that no column owns")]
    public async Task A_column_rename_forgets_a_stale_target_marker()
    {
        await using var scratch = await Scratch.OpenAsync("sqlite");
        await scratch.ExecuteAsync("CREATE TABLE t(id INTEGER, a TEXT)");
        await scratch.ExecuteAsync("CREATE TABLE orm_object_markers(object_key text NOT NULL PRIMARY KEY, marker text NOT NULL)");
        await scratch.ExecuteAsync("INSERT INTO orm_object_markers VALUES ('column:t.b', 'stale')");

        await ApplyAsync(scratch, new RenameColumn("t", "a", "b"));

        Assert.Equal("", await scratch.ScalarAsync(Markers));
    }

    [Fact(DisplayName = "after a soft column is renamed and its table renamed, the marker is keyed by the new table and "
        + "the new column, and the derived Downs walk back")]
    public async Task A_rename_chain_ends_on_the_new_table_and_the_new_column()
    {
        await using var scratch = await SoftAsync("t");
        var chain = MigrationContribution.Of(
            "0200_chain", Reversibility.Reversible,
            [new RenameColumn("t", "deleted_at", "x"), new RenameColumn("t", "x", "y"), new RenameTable("t", "u")]);

        await MigrationRunner.RunAsync(scratch.Db.DataSource, scratch.Db.Provider, [chain]);
        Assert.Equal($"column:u.y={Soft}", await scratch.ScalarAsync(Markers));
        await MigrationRunner.RevertAsync(scratch.Db.DataSource, scratch.Db.Provider, chain);

        Assert.Equal($"column:t.deleted_at={Soft}", await scratch.ScalarAsync(Markers));
    }

    [Fact(DisplayName = "an underscore in a table name is not a wildcard: renaming a_b moves no marker of aXb")]
    public async Task An_underscore_table_name_captures_no_marker_of_another_table()
    {
        await using var scratch = await SoftAsync("a_b", "aXb");

        await ApplyAsync(scratch, new RenameTable("a_b", "z"));

        Assert.Equal($"column:aXb.deleted_at={Soft};column:z.deleted_at={Soft}", await scratch.ScalarAsync(Markers));
    }

    [Fact(DisplayName = "a table whose column is named b.deleted_at beside a table a.b with a soft marker: renaming the "
        + "first is refused by name and every marker and table stays")]
    public async Task A_dotted_name_that_could_own_the_key_refuses_the_rename()
    {
        await using var scratch = await SoftAsync("a.b");
        await scratch.ExecuteAsync("CREATE TABLE a(id INTEGER, \"b.deleted_at\" TEXT)");
        var before = await scratch.ScalarAsync(Markers);

        var refusal = await Assert.ThrowsAsync<NotSupportedException>(
            () => ApplyAsync(scratch, new RenameTable("a", "x")));

        Assert.Contains("column:a.b.deleted_at", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("a.b", refusal.Message, StringComparison.Ordinal);
        Assert.Equal(before, await scratch.ScalarAsync(Markers));
        Assert.Equal("1", await scratch.ScalarAsync("SELECT count(*) FROM sqlite_master WHERE name = 'a'"));
    }

    [Fact(DisplayName = "a table a with only its plain soft marker beside a table a.b is renamed, its marker moved and "
        + "the marker of a.b left")]
    public async Task A_dotted_neighbour_with_no_real_clash_does_not_block_the_rename()
    {
        await using var scratch = await SoftAsync("a", "a.b");

        await ApplyAsync(scratch, new RenameTable("a", "x"));

        Assert.Equal($"column:a.b.deleted_at={Soft};column:x.deleted_at={Soft}", await scratch.ScalarAsync(Markers));
    }

    [Fact(DisplayName = "DropColumn of the soft column written in another case removes the marker whatever spelling "
        + "its writer used")]
    public async Task Drop_column_removes_the_marker_under_any_spelling()
    {
        await using var scratch = await SoftAsync("t");

        await ApplyAsync(scratch, new DropColumn("t", "DELETED_AT", false));

        Assert.Equal("", await scratch.ScalarAsync(Markers));
    }

    [Fact(DisplayName = "two marker rows that the engine's fold calls equal: the newest value moves and none of them is "
        + "left under the old name")]
    public async Task Two_fold_equal_rows_move_as_the_newest_one()
    {
        await using var scratch = await SoftAsync("t");
        await scratch.ExecuteAsync("DELETE FROM orm_object_markers");
        await scratch.ExecuteAsync(
            "INSERT INTO orm_object_markers (object_key, marker) VALUES ('column:T.deleted_at', 'older'), "
            + "('column:t.deleted_at', 'newer')");

        await ApplyAsync(scratch, new RenameTable("t", "u"));

        Assert.Equal("column:u.deleted_at=newer", await scratch.ScalarAsync(Markers));
        await ApplyAsync(scratch, new SoftDeleteColumn("u", "newer", true));
        Assert.Equal("0", await HasColumnAsync(scratch, "u", "deleted_at"));
    }

    [Fact(DisplayName = "the engine's fold is ASCII only: markers of e-acute and E-acute tables stay two markers")]
    public async Task Non_ascii_names_stay_apart()
    {
        await using var scratch = await SoftAsync("é", "É");

        await ApplyAsync(scratch, new RenameTable("é", "z"));

        Assert.Equal(
            $"column:z.deleted_at={Soft};column:É.deleted_at={Soft}",
            await scratch.ScalarAsync(Markers));
    }
}
