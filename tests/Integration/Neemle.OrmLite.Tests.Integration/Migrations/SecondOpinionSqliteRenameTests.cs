// Provenance (ORML-287, FULL, round 1): reviewer-authored, placed unchanged except this header and the removal of
// the Skip constant with its use. They were HELD (section 803.8) until ORML-386 landed the fix: the soft-delete
// marker follows a renamed table.
using Neemle.OrmLite.Nodes;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

public sealed class SecondOpinionSqliteRenameTests
{
    private static Task ApplyAsync(Scratch scratch, params Node[] nodes) =>
        MigrationRunner.ApplyAsync(scratch.Db.DataSource, scratch.Db.Provider, nodes);

    // L2: MAJOR, INTRODUCED for RenameTable.
    // src/Sqlite/SqliteMarkers.cs:37
    // Name-keyed marker consumption already existed in the parent.
    // Smallest fix: move the soft-delete ownership marker atomically with rename.
    [Fact]
    public async Task Soft_delete_ownership_follows_the_table_when_its_old_name_is_reused()
    {
        await using var scratch = await Scratch.OpenAsync("sqlite");
        await scratch.ExecuteAsync("CREATE TABLE t(id INTEGER)");

        await ApplyAsync(scratch, new SoftDeleteColumn("t", "0100_soft", false));
        await ApplyAsync(scratch, new RenameTable("t", "u"));

        // This column belongs to the replacement table's creator.
        await scratch.ExecuteAsync("CREATE TABLE t(id INTEGER, deleted_at TEXT)");

        await ApplyAsync(scratch, new SoftDeleteColumn("t", "0100_soft", true));
        await ApplyAsync(scratch, new SoftDeleteColumn("u", "0100_soft", true));

        var replacementColumn = await scratch.ScalarAsync(
            "SELECT count(*) FROM pragma_table_info('t') WHERE name = 'deleted_at'");
        var originalColumn = await scratch.ScalarAsync(
            "SELECT count(*) FROM pragma_table_info('u') WHERE name = 'deleted_at'");

        // HEAD produces ["0", "1"]: it removes the unowned column and keeps its own.
        Assert.Equal(new[] { "1", "0" }, new[] { replacementColumn, originalColumn });
    }
}
