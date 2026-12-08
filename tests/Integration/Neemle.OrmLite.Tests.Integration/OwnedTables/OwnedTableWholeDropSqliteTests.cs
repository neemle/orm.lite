using System.Data.Common;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Integration.OwnedTables;

// ORML-434 (owner decision B2, ADR D6) on a real SQLite file: DropTable, RenameTable, DropColumn and AlterColumn of
// the library's own tables are accepted, and each consequence the docs state under "Changing the library's own tables"
// is pinned here with the engine as the oracle. A reversal of the permission must change these cases first.
public sealed class OwnedTableWholeDropSqliteTests
{
    private sealed class Sqlite(DbDataSource source, ISqlProvider provider) : OwnedTableScenario(source, provider)
    {
        protected override string RawTriggerName => "orm_history_orders_u";

        // SQLite keeps the primary key of schema_migrations in the column the library reads, and the SQLite planner
        // refuses to drop a primary key column implicitly: the refusal is the planner's, not the owned-name rule's.
        public async Task VersionColumnIsKeptByTheEngineRuleAsync()
        {
            await SetupAsync();

            var refusal = await Assert.ThrowsAsync<NotSupportedException>(() =>
                ApplyAsync(new DropColumn("schema_migrations", "version")));
            await RunAsync(First(), Second());

            Assert.Contains("primary key", refusal.Message, StringComparison.Ordinal);
            Assert.Equal("1", await ScalarAsync(
                "SELECT count(*) FROM pragma_table_info('schema_migrations') WHERE name = 'version'"));
            Assert.Equal("1", await ScalarAsync("SELECT count(*) FROM counter"));
            Assert.Equal("2", await ScalarAsync("SELECT count(*) FROM schema_migrations"));
        }

        // SQLite rewrites the body of a trigger when its table is renamed: the capture goes on, into the renamed table,
        // and the library's name for the history table no longer exists.
        public async Task RenamedHistoryTableKeepsCapturingUnderItsNewNameAsync()
        {
            await SetupAsync();

            await ApplyAsync(new RenameTable("row_history", "row_history_old"));
            await ExecAsync("UPDATE orders SET note = 'c'");

            Assert.Equal("c", await NoteAsync());
            Assert.Equal("2", await ScalarAsync("SELECT count(*) FROM row_history_old"));
            var missing = await FailsAsync("SELECT count(*) FROM row_history");
            Assert.Contains("no such table", missing.Message, StringComparison.Ordinal);
        }

        // The object markers (SoftDeleteColumn writes one) live in a table of their own: dropped, the next marker
        // starts a new table and the earlier markers are gone; renamed, they stay in the renamed table.
        public async Task MarkersAreLostOrLeftBehindAsync(bool rename)
        {
            await RunAsync(First(), Marked("marked", "0003_marked", "v1"));
            var before = await ScalarAsync("SELECT count(*) FROM orm_object_markers");
            Assert.True(int.Parse(before, System.Globalization.CultureInfo.InvariantCulture) >= 2);

            Node change = rename
                ? new RenameTable("orm_object_markers", "orm_object_markers_old")
                : new DropTable("orm_object_markers");
            await ApplyAsync(change);
            await RunAsync(First(), Marked("marked", "0003_marked", "v1"), Marked("later", "0004_later", "v2"));

            Assert.Equal("1", await ScalarAsync("SELECT count(*) FROM orm_object_markers"));
            if (rename) Assert.Equal(before, await ScalarAsync("SELECT count(*) FROM orm_object_markers_old"));
        }

        private static MigrationContribution Marked(string table, string version, string marker) =>
            MigrationContribution.Of(
                version, Reversibility.Irreversible,
                [
                    new CreateTable(table, [new ColumnDef("id", new TypeRef(ColumnType.Uuid), false, true)]),
                    new SoftDeleteColumn(table, marker, false),
                ]);
    }

    private static async Task<(DbDataSource, ISqlProvider)> OpenAsync(SqliteFiles files)
    {
        var options = new OrmLiteOptions { Provider = "sqlite", Path = files.Path("owned.db") };
        await Task.CompletedTask;
        return (SqliteProviderFactory.Instance.CreateDataSource(options, DbLaneKind.Request),
            SqliteProviderFactory.Instance.CreateProvider(options));
    }

    private static async Task RunAsync(Func<Sqlite, Task> scenario)
    {
        using var files = new SqliteFiles();
        var (source, provider) = await OpenAsync(files);
        await using (source) await scenario(new Sqlite(source, provider));
    }

    [Fact(DisplayName = "dropping schema_migrations is accepted and the next run applies every migration again, on "
        + "SQLite")]
    public Task A_dropped_history_table_makes_every_migration_pending() =>
        RunAsync(s => s.HistoryDroppedMakesEveryMigrationPendingAsync());

    [Fact(DisplayName = "renaming schema_migrations is accepted, the versions stay in the renamed table and the next "
        + "run applies every migration again, on SQLite")]
    public Task A_renamed_history_table_leaves_the_versions_behind() =>
        RunAsync(s => s.HistoryRenamedLeavesTheVersionsBehindAsync());

    [Fact(DisplayName = "dropping the version column of schema_migrations is refused by the SQLite planner as a "
        + "primary key column and nothing changes")]
    public Task The_version_column_is_kept_by_the_engine_rule() =>
        RunAsync(s => s.VersionColumnIsKeptByTheEngineRuleAsync());

    [Fact(DisplayName = "altering a column of schema_migrations and of row_history is accepted and breaks neither the "
        + "next run nor the capture, on SQLite")]
    public Task Altered_columns_break_nothing() => RunAsync(s => s.AlteredColumnsBreakNothingAsync());

    [Fact(DisplayName = "after row_history is dropped the next write to a tracked table fails whole with no such "
        + "table, on SQLite")]
    public Task A_dropped_row_history_fails_the_next_tracked_write() => RunAsync(async s =>
    {
        var failure = await s.HistoryTableDroppedFailsTheNextTrackedWriteAsync();

        Assert.Contains("no such table", failure.Message, StringComparison.Ordinal);
    });

    [Fact(DisplayName = "renaming row_history on SQLite keeps capturing into the renamed table and the old name is "
        + "gone")]
    public Task A_renamed_row_history_keeps_capturing_under_the_new_name() =>
        RunAsync(s => s.RenamedHistoryTableKeepsCapturingUnderItsNewNameAsync());

    [Fact(DisplayName = "dropping a column of row_history that the capture writes fails the next tracked write whole, "
        + "on SQLite")]
    public Task A_dropped_history_column_fails_the_next_tracked_write() => RunAsync(async s =>
    {
        var failure = await s.HistoryColumnDroppedFailsTheNextTrackedWriteAsync();

        Assert.Contains("old_values", failure.Message, StringComparison.Ordinal);
    });

    [Theory(DisplayName = "dropping or renaming orm_object_markers is accepted: the earlier markers are gone from the "
        + "table the library reads")]
    [InlineData(false)]
    [InlineData(true)]
    public Task The_markers_are_lost_or_left_behind(bool rename) =>
        RunAsync(s => s.MarkersAreLostOrLeftBehindAsync(rename));

    [Fact(DisplayName = "the history triggers stay refused for a typed drop while a raw statement drops them and "
        + "capture stops, on SQLite")]
    public Task A_raw_statement_is_not_checked() => RunAsync(s => s.RawSqlIsNotCheckedAsync(
        "DROP TRIGGER orm_history_orders_u",
        "SELECT count(*) FROM sqlite_schema WHERE type = 'trigger' AND name = 'orm_history_orders_u'"));
}
