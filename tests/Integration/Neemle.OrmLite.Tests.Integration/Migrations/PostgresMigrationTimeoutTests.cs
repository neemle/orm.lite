using System.Diagnostics;
using Npgsql;
using Neemle.OrmLite.Postgres;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

// ORML-276 on a real PostgreSQL: the limits a migration declares are the server's own, for that migration's transaction.
public sealed class PostgresMigrationTimeoutTests
{
    private static readonly TimeSpan OneSecond = TimeSpan.FromSeconds(1);

    private static async Task RunAsync(string connectionString, params MigrationContribution[] all)
    {
        await using var source = NpgsqlDataSource.Create(connectionString);
        // A run that does not end when a limit is not honoured is cancelled instead of waiting on the held lock forever.
        using var guard = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        await MigrationRunner.RunAsync(source, PostgresProvider.Instance, all, guard.Token);
    }

    private static async Task<long> CountAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        return await MigrationRuns.ScalarAsync(connection, sql);
    }

    [SkippableFact(DisplayName = "a lock wait over the declared lock timeout fails the unit with the server's lock_not_available within the limit, rolls it back, and leaves no history row")]
    public async Task A_lock_wait_over_the_limit_fails_and_rolls_back()
    {
        await using var server = PostgresServer.Require();
        var database = await server.CreateDatabaseAsync();
        await PostgresServer.ExecAsync(database, "CREATE TABLE guarded (x integer)");
        await using var holder = new NpgsqlConnection(database);
        await holder.OpenAsync();
        await new NpgsqlCommand("BEGIN; LOCK TABLE guarded IN ACCESS EXCLUSIVE MODE", holder).ExecuteNonQueryAsync();
        var waiting = MigrationRuns.Plan(
            "0100_waits", "postgres", new MigrationOptions(LockTimeout: OneSecond),
            "CREATE TABLE marker (x integer)", "ALTER TABLE guarded ADD COLUMN y integer");

        var clock = Stopwatch.StartNew();
        var refusal = await Record.ExceptionAsync(() => RunAsync(database, waiting));
        clock.Stop();
        await new NpgsqlCommand("ROLLBACK", holder).ExecuteNonQueryAsync();

        Assert.Equal("55P03", Assert.IsType<PostgresException>(refusal).SqlState);
        MigrationRuns.AssertCutAt(clock.Elapsed, OneSecond);
        Assert.Equal(0, await CountAsync(database, "SELECT count(*) FROM schema_migrations WHERE version = '0100_waits'"));
        Assert.Equal(0, await CountAsync(database, "SELECT count(*) FROM pg_tables WHERE tablename = 'marker'"));

        await RunAsync(database, waiting);

        Assert.Equal(1, await CountAsync(database, "SELECT count(*) FROM schema_migrations WHERE version = '0100_waits'"));
    }

    [SkippableFact(DisplayName = "a statement over the declared statement timeout fails the unit with the server's query_canceled or the driver's timeout, rolls it back, and leaves no history row")]
    public async Task A_statement_over_the_limit_fails_and_rolls_back()
    {
        await using var server = PostgresServer.Require();
        var database = await server.CreateDatabaseAsync();
        var slow = MigrationRuns.Plan(
            "0100_slow", "postgres", new MigrationOptions(StatementTimeout: TimeSpan.FromMilliseconds(1500)),
            "CREATE TABLE marker (x integer)", "SELECT pg_sleep(30)");

        var clock = Stopwatch.StartNew();
        var refusal = await Record.ExceptionAsync(() => RunAsync(database, slow));
        clock.Stop();

        // The server's statement_timeout (1500 ms) and the driver's command timeout (the same limit in whole seconds, 2 s) are
        // both in force; whichever fires first ends the statement, and a loaded host can let the driver's win. The server's
        // own setting is proved apart, by reading it inside the unit.
        Assert.True(
            refusal is PostgresException { SqlState: "57014" } or NpgsqlException { InnerException: TimeoutException },
            refusal?.ToString());
        MigrationRuns.AssertCutAt(clock.Elapsed, TimeSpan.FromMilliseconds(1500));
        Assert.Equal(0, await CountAsync(database, "SELECT count(*) FROM schema_migrations WHERE version = '0100_slow'"));
        Assert.Equal(0, await CountAsync(database, "SELECT count(*) FROM pg_tables WHERE tablename = 'marker'"));
    }

    // A statement that fails with division by zero unless the transaction runs with the setting it names.
    private static string Expect(string setting, string value) =>
        $"SELECT 1 / CASE WHEN current_setting('{setting}') = '{value}' THEN 1 ELSE 0 END";

    [SkippableFact(DisplayName = "both settings are in force inside the declaring unit and gone in the next unit of the same run, which runs under the server's own")]
    public async Task The_settings_are_local_to_the_unit()
    {
        await using var server = PostgresServer.Require();
        var database = await server.CreateDatabaseAsync();
        var options = new MigrationOptions(TimeSpan.FromMilliseconds(2500), TimeSpan.FromMilliseconds(1500));

        await RunAsync(
            database,
            MigrationRuns.Plan("0100_declares", "postgres", options, Expect("lock_timeout", "2500ms"), Expect("statement_timeout", "1500ms")),
            MigrationRuns.Plan("0200_plain", "postgres", null, Expect("lock_timeout", "0"), Expect("statement_timeout", "0")),
            MigrationRuns.Plan("0300_lock_only", "postgres", new MigrationOptions(LockTimeout: TimeSpan.FromSeconds(3)), Expect("lock_timeout", "3s"), Expect("statement_timeout", "0")),
            MigrationRuns.Plan("0400_statement_only", "postgres", new MigrationOptions(StatementTimeout: TimeSpan.FromSeconds(3)), Expect("lock_timeout", "0"), Expect("statement_timeout", "3s")));

        Assert.Equal(4, await CountAsync(database, "SELECT count(*) FROM schema_migrations"));
    }

    [SkippableFact(DisplayName = "a setting that cannot be set gives the hook's transaction back, so the connection can begin another")]
    public async Task A_refused_setting_fails_the_unit()
    {
        await using var server = PostgresServer.Require();
        var database = await server.CreateDatabaseAsync();
        await using var source = NpgsqlDataSource.Create(database);
        await using var connection = await source.OpenConnectionAsync();
        await using var failing = new FailingSettings(connection);

        var refusal = await Record.ExceptionAsync(async () => await PostgresProvider.Instance.BeginMigrationUnitAsync(
            failing, source, new MigrationOptions(LockTimeout: OneSecond)));

        Assert.IsType<InvalidOperationException>(refusal);
        // The hook gave its transaction back: the connection can begin another, which it could not with one still open.
        await using var next = await connection.BeginTransactionAsync();
        Assert.Equal(1, await MigrationRuns.ScalarAsync(connection, "SELECT 1"));
    }
}
