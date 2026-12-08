using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Npgsql;

namespace Neemle.OrmLite.Tests.Integration.OwnedTables;

// ORML-434 (owner decision B2, ADR D6) on a real PostgreSQL: DropTable, RenameTable, DropColumn and AlterColumn of the
// library's own tables are accepted, and each consequence the docs state under "Changing the library's own tables" is
// pinned here with the server as the oracle (its SQLSTATE, a SELECT, a catalogue read). A reversal of the permission
// must change these cases first.
public sealed class OwnedTableWholeDropPostgresTests
{
    private sealed class Postgres(NpgsqlDataSource source) : OwnedTableScenario(source, PostgresProvider.Instance)
    {
        protected override string RawTriggerName => "row_history_u";

        // The primary key goes with the column on PostgreSQL, and the library reads and writes the column by name.
        public async Task VersionColumnDroppedBreaksEveryLaterRunAsync()
        {
            await SetupAsync();

            await ApplyAsync(new DropColumn("schema_migrations", "version"));
            var failure = await Assert.ThrowsAsync<PostgresException>(() => RunAsync(First(), Second()));

            Assert.Equal("42703", failure.SqlState);
            Assert.Equal("1", await ScalarAsync("SELECT count(*) FROM counter"));
            Assert.Null(await ScalarOrNullAsync("SELECT to_regclass('later')::text"));
        }

        // PostgreSQL does not rewrite the body of the capture function: it names row_history, so a renamed table is not
        // found and the write fails; the row written before the rename stays in the renamed table.
        public async Task RenamedHistoryTableFailsTheNextTrackedWriteAsync()
        {
            await SetupAsync();

            await ApplyAsync(new RenameTable("row_history", "row_history_old"));
            var failure = await Assert.ThrowsAsync<PostgresException>(() => ExecAsync("UPDATE orders SET note = 'c'"));

            Assert.Equal("42P01", failure.SqlState);
            Assert.Equal("b", await NoteAsync());
            Assert.Equal("1", await ScalarAsync("SELECT count(*) FROM row_history_old"));
        }

        private async Task<string?> ScalarOrNullAsync(string sql)
        {
            await using var connection = await Source.OpenConnectionAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = sql;
            return (await command.ExecuteScalarAsync()) is { } value and not DBNull ? value.ToString() : null;
        }
    }

    private static async Task RunAsync(Func<Postgres, Task> scenario)
    {
        await using var server = PostgresServer.Require();
        var database = await server.CreateDatabaseAsync();
        await using var source = NpgsqlDataSource.Create(database);
        await scenario(new Postgres(source));
    }

    [SkippableFact(DisplayName = "dropping schema_migrations is accepted and the next run applies every migration "
        + "again, on PostgreSQL")]
    public Task A_dropped_history_table_makes_every_migration_pending() =>
        RunAsync(s => s.HistoryDroppedMakesEveryMigrationPendingAsync());

    [SkippableFact(DisplayName = "renaming schema_migrations is accepted, the versions stay in the renamed table and "
        + "the next run applies every migration again, on PostgreSQL")]
    public Task A_renamed_history_table_leaves_the_versions_behind() =>
        RunAsync(s => s.HistoryRenamedLeavesTheVersionsBehindAsync());

    [SkippableFact(DisplayName = "dropping the version column of schema_migrations is accepted and every later run "
        + "fails on the missing column, on PostgreSQL")]
    public Task A_dropped_version_column_breaks_every_later_run() =>
        RunAsync(s => s.VersionColumnDroppedBreaksEveryLaterRunAsync());

    [SkippableFact(DisplayName = "altering a column of schema_migrations and of row_history is accepted and breaks "
        + "neither the next run nor the capture, on PostgreSQL")]
    public Task Altered_columns_break_nothing() => RunAsync(s => s.AlteredColumnsBreakNothingAsync());

    [SkippableFact(DisplayName = "after row_history is dropped the next write to a tracked table fails whole with "
        + "undefined table 42P01, on PostgreSQL")]
    public Task A_dropped_row_history_fails_the_next_tracked_write() => RunAsync(async s =>
    {
        var failure = await s.HistoryTableDroppedFailsTheNextTrackedWriteAsync();

        Assert.Equal("42P01", Assert.IsType<PostgresException>(failure).SqlState);
    });

    [SkippableFact(DisplayName = "renaming row_history fails the next tracked write whole because the capture function "
        + "names it, on PostgreSQL")]
    public Task A_renamed_row_history_fails_the_next_tracked_write() =>
        RunAsync(s => s.RenamedHistoryTableFailsTheNextTrackedWriteAsync());

    [SkippableFact(DisplayName = "dropping a column of row_history that the capture writes fails the next tracked "
        + "write whole with undefined column 42703, on PostgreSQL")]
    public Task A_dropped_history_column_fails_the_next_tracked_write() => RunAsync(async s =>
    {
        var failure = await s.HistoryColumnDroppedFailsTheNextTrackedWriteAsync();

        Assert.Equal("42703", Assert.IsType<PostgresException>(failure).SqlState);
    });

    [SkippableFact(DisplayName = "the history triggers stay refused for a typed drop while a raw statement drops them "
        + "and capture stops, on PostgreSQL")]
    public Task A_raw_statement_is_not_checked() => RunAsync(s => s.RawSqlIsNotCheckedAsync(
        "DROP TRIGGER row_history_u ON orders",
        "SELECT count(*) FROM pg_trigger WHERE tgname = 'row_history_u' AND NOT tgisinternal"));
}
