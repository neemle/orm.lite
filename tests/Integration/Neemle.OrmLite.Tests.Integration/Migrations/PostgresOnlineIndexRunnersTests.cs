using Neemle.OrmLite.Postgres;
using Npgsql;
using Xunit.Abstractions;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

public sealed class PostgresOnlineIndexRunnersTests(ITestOutputHelper output)
{
    private const string Version = "0100_items_email";

    private const string BuildBehindWriter =
        "SELECT count(*) FROM pg_stat_progress_create_index "
        + "WHERE datname = current_database() AND phase = 'waiting for writers before build'";

    private const string WaitingForRunLock =
        "SELECT count(*) FROM pg_stat_activity "
        + "WHERE datname = current_database() AND wait_event_type = 'Lock' AND wait_event = 'advisory'";

    private const string Valid =
        "SELECT count(*) FROM pg_index WHERE indexrelid = to_regclass('items_email_ix') AND indisvalid";

    private const string Recorded = "SELECT count(*) FROM schema_migrations WHERE version = '0100_items_email'";

    private static readonly TimeSpan PastDeadlockCheck = TimeSpan.FromSeconds(2);

    private sealed class EmailIndex : Migration
    {
        public override void Up(MigrationBuilder builder) =>
            builder.CreateIndexConcurrently("items_email_ix", "items", "email");
    }

    private const string HoldRunLock = "SELECT pg_advisory_lock(727274)";

    private static async Task RunAsync(string connectionString)
    {
        await using var source = NpgsqlDataSource.Create(connectionString);
        using var guard = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        await MigrationRunner.RunAsync(
            source, PostgresProvider.Instance,
            [MigrationContribution.For<EmailIndex>(Version, Reversibility.Reversible, false)], guard.Token);
    }

    private static string Outcome(Exception? failure) => failure switch
    {
        null => "completed",
        PostgresException engine => $"{engine.SqlState} {engine.MessageText}",
        _ => $"{failure.GetType().Name}: {failure.Message}",
    };

    [SkippableFact(DisplayName = "a second runner that waits for the run lock while the first builds an index concurrently does not deadlock the build, and both runs complete")]
    public async Task A_second_runner_waits_without_stopping_the_build()
    {
        await using var server = PostgresServer.Require();
        var database = await server.CreateDatabaseAsync();
        await PostgresServer.ExecAsync(database, "CREATE TABLE items (id serial PRIMARY KEY, email text NOT NULL)");
        await using var writer = new NpgsqlConnection(database);
        await writer.OpenAsync();
        await using var insert = new NpgsqlCommand(
            "BEGIN; INSERT INTO items (email) VALUES ('writer@example.test')", writer);
        await insert.ExecuteNonQueryAsync();

        var first = RunAsync(database);
        await OnlineBarrier.UntilAsync(database, BuildBehindWriter, first);
        var second = RunAsync(database);
        await OnlineBarrier.UntilAsync(database, WaitingForRunLock, second);
        await Task.Delay(PastDeadlockCheck);
        await using var commit = new NpgsqlCommand("COMMIT", writer);
        await commit.ExecuteNonQueryAsync();
        var firstFailure = await Record.ExceptionAsync(() => first);
        var secondFailure = await Record.ExceptionAsync(() => second);

        await using var observer = new NpgsqlConnection(database);
        await observer.OpenAsync();
        var valid = await MigrationRuns.ScalarAsync(observer, Valid);
        var recorded = await MigrationRuns.ScalarAsync(observer, Recorded);
        output.WriteLine($"MEASURED first runner: {Outcome(firstFailure)}");
        output.WriteLine($"MEASURED second runner: {Outcome(secondFailure)}");
        output.WriteLine($"MEASURED valid index: {valid}, history rows: {recorded}");

        Assert.Equal("completed | completed", $"{Outcome(firstFailure)} | {Outcome(secondFailure)}");
        Assert.Equal(1, valid);
        Assert.Equal(1, recorded);
    }

    [SkippableTheory(DisplayName = "a runner behind a held run lock still gives up at its session's lock_timeout or its command timeout")]
    [InlineData("-c lock_timeout=600", 30, "PostgresException 55P03")]
    [InlineData(null, 1, "NpgsqlException TimeoutException")]
    public async Task A_waiting_runner_keeps_its_limits(string? options, int commandTimeout, string expected)
    {
        await using var server = PostgresServer.Require();
        var database = await server.CreateDatabaseAsync();
        await using var holder = new NpgsqlConnection(database);
        await holder.OpenAsync();
        await using var take = new NpgsqlCommand(HoldRunLock, holder);
        await take.ExecuteNonQueryAsync();
        var limited = new NpgsqlConnectionStringBuilder(database) { Options = options, CommandTimeout = commandTimeout };

        var failure = await Record.ExceptionAsync(() => RunAsync(limited.ConnectionString));

        output.WriteLine($"MEASURED runner behind a held run lock: {Outcome(failure)}");
        var cause = failure is PostgresException engine ? engine.SqlState : failure?.InnerException?.GetType().Name;
        Assert.Equal(expected, $"{failure?.GetType().Name} {cause}");
    }
}
