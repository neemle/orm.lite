// Provenance (ORML-287, FULL, round 1): reviewer-authored, placed unchanged except this header and the Skip constant with
// its use. HELD (section 803.8) and allow-listed in tests/integration-allowlist.txt: a RenameTable of a table in a Script that installs its history is planned past the guard, and the soft-delete marker stays under the old table name (introduced, design amendment owed); ORML-386 owes the fix or the decision.
using Neemle.OrmLite.Nodes;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

public sealed class SecondOpinionSqliteRenameTests
{
    private const string Held = "HELD (section 803.8): ORML-386 owes the fix or the decision (ORML-287 FULL round 1).";

    private static Task ApplyAsync(Scratch scratch, params Node[] nodes) =>
        MigrationRunner.ApplyAsync(scratch.Db.DataSource, scratch.Db.Provider, nodes);

    // L1: MAJOR, INTRODUCED for RenameTable.
    // src/Sqlite/SqliteHistoryPlan.cs:85
    // src/Sqlite/SqliteMigrationPlanner.cs:110
    // The eager Script planning mechanism already existed in the parent.
    // Smallest safe fix: reject this dependent Script, or plan and execute its
    // children in order within the same transaction.
    [Fact(Skip = Held)]
    public async Task Script_cannot_install_history_then_rename_past_the_guard()
    {
        await using var scratch = await Scratch.OpenAsync("sqlite");
        await scratch.ExecuteAsync(
            "CREATE TABLE t(id TEXT PRIMARY KEY, name TEXT, deleted_at TEXT)");

        Assert.Equal("0", await scratch.ScalarAsync(
            "SELECT count(*) FROM sqlite_master WHERE type = 'trigger' AND tbl_name = 't'"));

        var install = RowHistoryDdl.Install(
            [new RowHistoryTable("t", "id", "deleted_at", "", [])]);
        var script = new Script(NodeList.Of([install, new RenameTable("t", "u")]));

        var refusal = await Record.ExceptionAsync(() => ApplyAsync(scratch, script));

        // HEAD returns normally: both children were planned before installation.
        Assert.IsAssignableFrom<NotSupportedException>(refusal);
        Assert.Contains("history", refusal!.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("1", await scratch.ScalarAsync(
            "SELECT count(*) FROM sqlite_master WHERE type = 'table' AND name = 't'"));
        Assert.Equal("0", await scratch.ScalarAsync(
            "SELECT count(*) FROM sqlite_master WHERE type = 'table' AND name = 'u'"));
        Assert.Equal("0", await scratch.ScalarAsync(
            "SELECT count(*) FROM sqlite_master WHERE type = 'trigger' AND tbl_name = 'u'"));
    }

    // L2: MAJOR, INTRODUCED for RenameTable.
    // src/Sqlite/SqliteHistoryPlan.cs:88
    // src/Sqlite/SqliteMarkers.cs:37
    // Name-keyed marker consumption already existed in the parent.
    // Smallest fix: move the soft-delete ownership marker atomically with rename.
    [Fact(Skip = Held)]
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
