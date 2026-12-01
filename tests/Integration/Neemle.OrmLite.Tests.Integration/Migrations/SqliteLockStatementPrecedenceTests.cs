using System.Diagnostics;
using Microsoft.Data.Sqlite;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

// ORML-276 on a real SQLite file whose write lock another connection holds while the unit begins: when a migration
// declares BOTH limits, the lock timeout alone bounds the wait for that lock (the statement timeout neither lengthens it
// nor cuts it short), and a statement timeout declared alone leaves that wait as it is for a migration with no options.
public sealed class SqliteLockStatementPrecedenceTests
{
    private static OrmLiteOptions Options(string connectionString) =>
        new() { Provider = "sqlite", ConnectionString = connectionString };

    private static async Task<SqliteConnection> OpenAsync(string connectionString)
    {
        var connection = new SqliteConnection(connectionString + ";Pooling=False");
        await connection.OpenAsync();
        return connection;
    }

    // One migration with `options` begins while another connection holds the write lock for `hold` (the hold ends when
    // the run does, if that is sooner). The clock starts when the lock is taken, which is between the run's history
    // read and the unit's begin.
    private static async Task<(Exception? Failure, TimeSpan Elapsed, long Recorded)> RunHeldAsync(
        MigrationOptions options, TimeSpan hold)
    {
        using var files = new SqliteFiles();
        var connectionString = "Data Source=" + files.Path("held.db");
        var source = SqliteProviderFactory.Instance.CreateDataSource(Options(connectionString), DbLaneKind.Request);
        var provider = SqliteProviderFactory.Instance.CreateProvider(Options(connectionString));
        await MigrationRunner.RunAsync(
            source, provider, [MigrationRuns.Plan("0001_seed", "sqlite", null, "CREATE TABLE seeded (x INTEGER)")]);
        await using var holder = await OpenAsync(connectionString);
        var waiting = MigrationRuns.Plan("0100_waits", "sqlite", options, "CREATE TABLE made (x INTEGER)");
        using var ended = new CancellationTokenSource();
        Task? releasing = null;
        var clock = new Stopwatch();

        var failure = await Record.ExceptionAsync(() => MigrationRunner.RunAsync(source, provider, [
            MigrationRuns.Before(waiting, () =>
            {
                SqliteFiles.ExecAsync(holder, "BEGIN IMMEDIATE").GetAwaiter().GetResult();
                clock.Start();
                releasing = Task.Run(async () =>
                {
                    try
                    {
                        await Task.Delay(hold, ended.Token);
                    }
                    catch (OperationCanceledException)
                    {
                    }
                    await SqliteFiles.ExecAsync(holder, "ROLLBACK");
                });
            }),
        ]));
        clock.Stop();
        await ended.CancelAsync();
        await releasing!;

        await using var check = await OpenAsync(connectionString);
        var recorded = await MigrationRuns.ScalarAsync(
            check, "SELECT count(*) FROM schema_migrations WHERE version = '0100_waits'");
        return (failure, clock.Elapsed, recorded);
    }

    [Fact(DisplayName = "a short lock timeout bounds the wait for a held write lock, whatever longer statement timeout the migration declares")]
    public async Task A_short_lock_timeout_is_not_lengthened_by_a_long_statement_timeout()
    {
        var (failure, elapsed, recorded) = await RunHeldAsync(
            new MigrationOptions(TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(60)), TimeSpan.FromSeconds(15));

        Assert.IsType<SqliteException>(failure);
        Assert.InRange(elapsed, TimeSpan.FromMilliseconds(700), TimeSpan.FromSeconds(8));
        Assert.Equal(0, recorded);
    }

    [Fact(DisplayName = "a long lock timeout waits out a held write lock, whatever shorter statement timeout the migration declares, and the unit commits")]
    public async Task A_long_lock_timeout_is_not_cut_short_by_a_short_statement_timeout()
    {
        var (failure, elapsed, recorded) = await RunHeldAsync(
            new MigrationOptions(TimeSpan.FromSeconds(60), TimeSpan.FromSeconds(1)), TimeSpan.FromSeconds(3));

        Assert.Null(failure);
        Assert.True(elapsed >= TimeSpan.FromSeconds(2.5), $"began after {elapsed}, before the lock was given up");
        Assert.Equal(1, recorded);
    }

    [Fact(DisplayName = "a statement timeout declared alone leaves the wait for a held write lock as it is for a migration with no options")]
    public async Task A_statement_timeout_alone_leaves_the_lock_wait()
    {
        var (failure, elapsed, recorded) = await RunHeldAsync(
            new MigrationOptions(StatementTimeout: TimeSpan.FromSeconds(1)), TimeSpan.FromSeconds(3));

        Assert.Null(failure);
        Assert.True(elapsed >= TimeSpan.FromSeconds(2.5), $"began after {elapsed}, before the lock was given up");
        Assert.Equal(1, recorded);
    }
}
