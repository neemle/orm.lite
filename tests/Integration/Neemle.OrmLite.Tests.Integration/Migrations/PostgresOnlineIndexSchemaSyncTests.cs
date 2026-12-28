using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Npgsql;
using Xunit.Abstractions;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

public sealed class PostgresOnlineIndexSchemaSyncTests(ITestOutputHelper output)
{
    private const string Version = "0100_items_email";

    private const string BuildBehindWriter =
        "SELECT count(*) FROM pg_stat_progress_create_index "
        + "WHERE datname = current_database() AND phase = 'waiting for writers before build'";

    private const string WaitingForRunLock =
        "SELECT count(*) FROM pg_locks "
        + "WHERE database = (SELECT oid FROM pg_database WHERE datname = current_database()) "
        + "AND locktype = 'advisory' AND classid = 0 AND objid = 727274 AND objsubid = 1 AND NOT granted";

    private const string Valid =
        "SELECT count(*) FROM pg_index WHERE indexrelid = to_regclass('items_email_ix') AND indisvalid";

    private const string Added =
        "SELECT count(*) FROM information_schema.columns WHERE table_name = 'notes' AND column_name = 'body'";

    private static readonly TimeSpan PastDeadlockCheck = TimeSpan.FromSeconds(2);

    private sealed class EmailIndex : Migration
    {
        public override void Up(MigrationBuilder builder) =>
            builder.CreateIndexConcurrently("items_email_ix", "items", "email");
    }

    private static OrmSchema Notes(bool added)
    {
        var notes = EntityDescriptor.Of("Note", "notes", true).Property("Id", "id", ColumnType.Text, false, true);
        if (added) notes.Property("Body", "body", ColumnType.Text, true, false);
        return OrmSchema.Of("it_run_lock_sync", notes);
    }

    private static async Task RunAsync(string connectionString)
    {
        await using var source = NpgsqlDataSource.Create(connectionString);
        using var guard = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        await MigrationRunner.RunAsync(
            source, PostgresProvider.Instance,
            [MigrationContribution.For<EmailIndex>(Version, Reversibility.Reversible, false)], guard.Token);
    }

    private static string Outcome(Exception? failure) => failure is null
        ? "completed"
        : $"{failure.GetType().Name}: {failure.Message} {failure.InnerException?.Message}";

    [SkippableFact(DisplayName = "a development schema sync that waits for the run lock while a runner builds an index concurrently does not deadlock the build, and both complete")]
    public async Task A_waiting_sync_does_not_stop_the_build()
    {
        await using var scratch = await Scratch.OpenAsync("postgres");
        var database = scratch.PostgresConnection;
        await scratch.Db.MigrateAsync(Notes(added: false).Contributions());
        await PostgresServer.ExecAsync(database, "CREATE TABLE items (id serial PRIMARY KEY, email text NOT NULL)");
        await using var writer = new NpgsqlConnection(database);
        await writer.OpenAsync();
        await using var insert = new NpgsqlCommand(
            "BEGIN; INSERT INTO items (email) VALUES ('writer@example.test')", writer);
        await insert.ExecuteNonQueryAsync();

        var runner = RunAsync(database);
        await OnlineBarrier.UntilAsync(database, BuildBehindWriter, runner);
        using var guard = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        var sync = DevelopmentSchemaSync.ApplyAsync(scratch.Db, Notes(added: true), guard.Token);
        await OnlineBarrier.UntilAsync(database, WaitingForRunLock, sync);
        await Task.Delay(PastDeadlockCheck);
        await using var commit = new NpgsqlCommand("COMMIT", writer);
        await commit.ExecuteNonQueryAsync();
        var runnerFailure = await Record.ExceptionAsync(() => runner);
        var syncFailure = await Record.ExceptionAsync(() => sync);

        await using var observer = new NpgsqlConnection(database);
        await observer.OpenAsync();
        var valid = await MigrationRuns.ScalarAsync(observer, Valid);
        var added = await MigrationRuns.ScalarAsync(observer, Added);
        output.WriteLine($"MEASURED runner: {Outcome(runnerFailure)}");
        output.WriteLine($"MEASURED sync: {Outcome(syncFailure)}");
        output.WriteLine($"MEASURED valid index: {valid}, added columns: {added}");

        Assert.Equal("completed | completed", $"{Outcome(runnerFailure)} | {Outcome(syncFailure)}");
        Assert.Equal(1, valid);
        Assert.Equal(1, added);
    }
}
