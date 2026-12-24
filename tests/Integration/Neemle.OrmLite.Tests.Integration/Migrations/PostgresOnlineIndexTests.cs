using Neemle.OrmLite.Postgres;
using Npgsql;
using Xunit.Abstractions;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

public sealed class PostgresOnlineIndexTests(ITestOutputHelper output)
{
    private const string Version = "0100_items_email";

    private const string Stalled =
        "SELECT count(*) FROM pg_stat_progress_create_index "
        + "WHERE datname = current_database() AND phase = 'waiting for old snapshots'";

    private const string LongRunning =
        "SELECT count(*) FROM pg_stat_activity WHERE datname = current_database() AND state = 'active' "
        + "AND query LIKE 'CREATE INDEX CONCURRENTLY%' AND clock_timestamp() - query_start > interval '3 seconds'";

    private const string Building =
        "SELECT state || ' ' || query FROM pg_stat_activity WHERE pid IN "
        + "(SELECT pid FROM pg_stat_progress_create_index WHERE datname = current_database())";

    private const string Valid =
        "SELECT count(*) FROM pg_index WHERE indexrelid = to_regclass('items_email_ix') AND indisvalid";

    private const string Present = "SELECT count(*) FROM pg_index WHERE indexrelid = to_regclass('items_email_ix')";

    private const string Recorded = "SELECT count(*) FROM schema_migrations WHERE version = '0100_items_email'";

    private sealed class EmailIndex : Migration
    {
        public override void Up(MigrationBuilder builder) =>
            builder.CreateIndexConcurrently("items_email_ix", "items", "email");
    }

    private static MigrationContribution Contribution() =>
        MigrationContribution.For<EmailIndex>(Version, Reversibility.Reversible, false);

    private static async Task<string> CreateItemsAsync(PostgresServer server)
    {
        var database = await server.CreateDatabaseAsync();
        await PostgresServer.ExecAsync(database, "CREATE TABLE items (id serial PRIMARY KEY, email text NOT NULL)");
        await PostgresServer.ExecAsync(
            database, "INSERT INTO items (email) SELECT 'user' || n || '@example.test' FROM generate_series(1, 500) n");
        return database;
    }

    private static async Task RunAsync(string connectionString)
    {
        await using var source = NpgsqlDataSource.Create(connectionString);
        using var guard = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        await MigrationRunner.RunAsync(source, PostgresProvider.Instance, [Contribution()], guard.Token);
    }

    private static async Task<long> CountAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        return await MigrationRuns.ScalarAsync(connection, sql);
    }

    private static async Task<string> TextAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync();
        var lines = new List<string>();
        while (await reader.ReadAsync()) lines.Add(reader.GetString(0));
        return string.Join("\n", lines);
    }

    [SkippableFact(DisplayName = "while a concurrent build waits for an older transaction an insert is not blocked and no history row exists, and after release the index is valid, recorded and used")]
    public async Task A_build_does_not_block_writes()
    {
        await using var server = PostgresServer.Require();
        var database = await CreateItemsAsync(server);
        await using var barrier = await OnlineBarrier.HoldAsync(database, "items");

        var run = RunAsync(database);
        await OnlineBarrier.UntilAsync(database, Stalled, run);
        await PostgresServer.ExecAsync(
            database, "SET lock_timeout = '2s'; INSERT INTO items (email) VALUES ('during@example.test')");
        var validDuring = await CountAsync(database, Valid);
        var recordedDuring = await CountAsync(database, Recorded);
        var building = await TextAsync(database, Building);
        var waiting = !run.IsCompleted;
        await barrier.ReleaseAsync();
        await run;
        var plan = await TextAsync(
            database, "SET enable_seqscan = off; EXPLAIN SELECT id FROM items WHERE email = 'during@example.test'");
        output.WriteLine($"MEASURED {Stalled}: 1 while an older repeatable read transaction is open");
        output.WriteLine($"MEASURED {Building}: {building}");
        output.WriteLine($"MEASURED {Valid}: {validDuring} during the build, {await CountAsync(database, Valid)} after it");

        Assert.True(waiting);
        Assert.Equal(0, validDuring);
        Assert.Equal(0, recordedDuring);
        Assert.StartsWith("active CREATE INDEX CONCURRENTLY", building, StringComparison.Ordinal);
        Assert.Equal(1, await CountAsync(database, Valid));
        Assert.Equal(1, await CountAsync(database, Recorded));
        Assert.Contains("items_email_ix", plan, StringComparison.Ordinal);
    }

    [SkippableFact(DisplayName = "a build held longer than the connection's command timeout still completes")]
    public async Task A_build_has_no_command_timeout()
    {
        await using var server = PostgresServer.Require();
        var database = await CreateItemsAsync(server);
        var impatient = new NpgsqlConnectionStringBuilder(database) { CommandTimeout = 1 }.ConnectionString;
        await using var barrier = await OnlineBarrier.HoldAsync(database, "items");

        var run = RunAsync(impatient);
        await OnlineBarrier.UntilAsync(database, LongRunning, run);
        await barrier.ReleaseAsync();
        await run;

        Assert.Equal(1, await CountAsync(database, Valid));
        Assert.Equal(1, await CountAsync(database, Recorded));
    }

    [SkippableFact(DisplayName = "the derived revert drops the concurrent index and the migration applies again")]
    public async Task Down_drops_the_index_and_up_runs_again()
    {
        await using var server = PostgresServer.Require();
        var database = await CreateItemsAsync(server);
        await RunAsync(database);
        await using var source = NpgsqlDataSource.Create(database);

        await MigrationRunner.RevertAsync(source, PostgresProvider.Instance, Contribution());

        Assert.Equal(0, await CountAsync(database, Present));
        Assert.Equal(0, await CountAsync(database, Recorded));

        await RunAsync(database);

        Assert.Equal(1, await CountAsync(database, Valid));
        Assert.Equal(1, await CountAsync(database, Recorded));
    }

    [SkippableFact(DisplayName = "the server refuses a concurrent build inside a transaction block")]
    public async Task A_transaction_block_refuses_the_build()
    {
        const string Statement = "CREATE INDEX CONCURRENTLY items_email_ix ON items (email)";
        await using var server = PostgresServer.Require();
        var database = await CreateItemsAsync(server);
        await using var connection = new NpgsqlConnection(database);
        await connection.OpenAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await using var command = new NpgsqlCommand(Statement, connection, transaction);

        var refusal = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync());

        output.WriteLine($"MEASURED {Statement} inside BEGIN: {refusal.SqlState} {refusal.MessageText}");
        Assert.Equal("25001", refusal.SqlState);
    }
}
