using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

// ORML-287 (AC5): a table that carries row history is not renamed by RenameTable, on either engine. Row history is one
// shared table, row_history, keyed by the name of the table as text and written by triggers; what a rename does to it is
// pinned first (the Raw statement, which is the escape), then the refusal that keeps a typed rename from doing it.
public sealed class RenameTableHistoryTests
{
    private static readonly Guid Row = Guid.Parse("11111111-1111-1111-1111-111111111111");

    private static Node CreateTable(string name) =>
        new CreateTable(name, NodeList.Of(
        [
            new ColumnDef("id", new TypeRef(ColumnType.Uuid), false, true),
            new ColumnDef("name", new TypeRef(ColumnType.Text)),
            new ColumnDef("deleted_at", new TypeRef(ColumnType.Timestamp)),
        ]));

    private static Node Install(string table) =>
        RowHistoryDdl.Install([new RowHistoryTable(table, "id", "deleted_at", "", [])]);

    private static Task ApplyAsync(Scratch scratch, params Node[] operations) =>
        MigrationRunner.ApplyAsync(scratch.Db.DataSource, scratch.Db.Provider, operations);

    // Table t with row history installed, one row inserted and updated once: one history row under "t".
    private static async Task<Scratch> HistoryAsync(string provider)
    {
        var scratch = await Scratch.OpenAsync(provider);
        await ApplyAsync(scratch, CreateTable("t"), Install("t"));
        await ExecuteAsync(scratch, $"INSERT INTO t (id, name) VALUES ('{Row}', 'a')");
        await ExecuteAsync(scratch, "UPDATE t SET name = 'b'");
        return scratch;
    }

    // Through the library's own connection: the history triggers of SQLite call a function that only it registers.
    private static async Task ExecuteAsync(Scratch scratch, string sql)
    {
        await using var connection = await scratch.Db.DataSource.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    private static async Task<long> CountAsync(Scratch scratch, string sql) => long.Parse((await scratch.ScalarAsync(sql))!);

    private static Task<long> HistoryOfAsync(Scratch scratch, string table) =>
        CountAsync(scratch, "SELECT count(*) FROM row_history WHERE source_table = '" + table + "'");

    private static Task<long> TablesAsync(Scratch scratch, string name) => CountAsync(scratch, scratch.Provider == "sqlite"
        ? "SELECT count(*) FROM sqlite_master WHERE type = 'table' AND name = '" + name + "'"
        : "SELECT count(*) FROM pg_class WHERE relkind = 'r' AND relname = '" + name + "'");

    private static Task<long> TriggersAsync(Scratch scratch, string table) => CountAsync(scratch, scratch.Provider == "sqlite"
        ? "SELECT count(*) FROM sqlite_master WHERE type = 'trigger' AND tbl_name = '" + table + "'"
        : "SELECT count(*) FROM pg_trigger WHERE tgrelid = '" + table + "'::regclass AND NOT tgisinternal");

    [SkippableTheory(DisplayName = "a Raw rename of a table with history splits it: PostgreSQL writes new rows under the new name, SQLite keeps writing under the old one and a reconcile of the new name captures twice")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task A_raw_rename_leaves_the_history_wrong(string provider)
    {
        await using var scratch = await HistoryAsync(provider);
        Assert.Equal(1, await HistoryOfAsync(scratch, "t"));

        await ExecuteAsync(scratch, "ALTER TABLE t RENAME TO u");
        await ExecuteAsync(scratch, "UPDATE u SET name = 'c'");

        if (provider == "postgres")
        {
            Assert.Equal(1, await HistoryOfAsync(scratch, "t"));
            Assert.Equal(1, await HistoryOfAsync(scratch, "u"));
            return;
        }
        Assert.Equal(2, await HistoryOfAsync(scratch, "t"));
        Assert.Equal(0, await HistoryOfAsync(scratch, "u"));
        await ApplyAsync(scratch, Install("u"));
        await ExecuteAsync(scratch, "UPDATE u SET name = 'd'");
        Assert.Equal(3, await HistoryOfAsync(scratch, "t"));
        Assert.Equal(1, await HistoryOfAsync(scratch, "u"));
        Assert.Equal(4, await TriggersAsync(scratch, "u"));
    }

    [SkippableTheory(DisplayName = "RenameTable of a table with history is refused by name, and the table, its rows, its triggers and its history are as they were")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task A_table_with_history_is_refused(string provider)
    {
        await using var scratch = await HistoryAsync(provider);

        var refusal = await Assert.ThrowsAnyAsync<Exception>(() => ApplyAsync(scratch, new RenameTable("t", "u")));

        Assert.Contains("history", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("t", refusal.Message, StringComparison.Ordinal);
        Assert.Equal(1, await TablesAsync(scratch, "t"));
        Assert.Equal(0, await TablesAsync(scratch, "u"));
        Assert.Equal(1, await CountAsync(scratch, "SELECT count(*) FROM t"));
        Assert.Equal(2, await TriggersAsync(scratch, "t"));
        Assert.Equal(1, await HistoryOfAsync(scratch, "t"));
        await ExecuteAsync(scratch, "UPDATE t SET name = 'c'");
        Assert.Equal(2, await HistoryOfAsync(scratch, "t"));
    }

    [SkippableTheory(DisplayName = "a migration run that renames a table with history is refused and records nothing: the unit is rolled back with the version")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task A_refused_rename_rolls_the_unit_back(string provider)
    {
        await using var scratch = await HistoryAsync(provider);
        var version = MigrationContribution.Of(
            "0100_rename", Reversibility.Reversible, [CreateTable("made"), new RenameTable("t", "u")]);

        await Assert.ThrowsAnyAsync<Exception>(() =>
            MigrationRunner.RunAsync(scratch.Db.DataSource, scratch.Db.Provider, [version]));

        Assert.Equal(0, await TablesAsync(scratch, "made"));
        Assert.Equal(1, await TablesAsync(scratch, "t"));
        Assert.Equal(0, await CountAsync(scratch, "SELECT count(*) FROM schema_migrations WHERE version = '0100_rename'"));
    }

    [SkippableTheory(DisplayName = "one history trigger alone is enough to refuse the rename, whichever one is left")]
    [InlineData("sqlite", "orm_history_t_u")]
    [InlineData("sqlite", "orm_history_t_d")]
    [InlineData("postgres", "row_history_u")]
    [InlineData("postgres", "row_history_d")]
    public async Task One_trigger_is_enough(string provider, string dropped)
    {
        await using var scratch = await HistoryAsync(provider);
        await ExecuteAsync(scratch, "DROP TRIGGER " + dropped + (provider == "postgres" ? " ON t" : ""));
        Assert.Equal(1, await TriggersAsync(scratch, "t"));

        await Assert.ThrowsAnyAsync<Exception>(() => ApplyAsync(scratch, new RenameTable("t", "u")));

        Assert.Equal(1, await TablesAsync(scratch, "t"));
        Assert.Equal(0, await TablesAsync(scratch, "u"));
    }

    [SkippableTheory(DisplayName = "a table without history renames while another table carries it, and a soft-delete column alone is not history")]
    [InlineData("sqlite")]
    [InlineData("postgres")]
    public async Task A_table_without_history_renames(string provider)
    {
        await using var scratch = await HistoryAsync(provider);
        await ApplyAsync(scratch, CreateTable("plain"));
        await ExecuteAsync(scratch, $"INSERT INTO plain (id, name) VALUES ('{Row}', 'a')");

        await ApplyAsync(scratch, new RenameTable("plain", "renamed"));

        Assert.Equal(0, await TablesAsync(scratch, "plain"));
        Assert.Equal(1, await TablesAsync(scratch, "renamed"));
        Assert.Equal(1, await CountAsync(scratch, "SELECT count(*) FROM renamed"));
        Assert.Equal(1, await TablesAsync(scratch, "t"));
        Assert.Equal(2, await TriggersAsync(scratch, "t"));
        Assert.Equal(1, await HistoryOfAsync(scratch, "t"));
    }
}
