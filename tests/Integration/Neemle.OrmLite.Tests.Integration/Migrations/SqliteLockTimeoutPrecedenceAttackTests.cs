// §803 FULL proposal (ORML-276, FULL, round 2); placed unchanged.
using System.Diagnostics;
using Microsoft.Data.Sqlite;
using Neemle.OrmLite.Sqlite;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

public sealed class SqliteLockTimeoutPrecedenceAttackTests
{
    [Fact]
    public async Task R3_Statement_timeout_does_not_extend_BEGIN_lock_wait()
    {
        var connectionString =
            $"Data Source=round_two_{Guid.NewGuid():N};" +
            "Mode=Memory;Cache=Shared;Pooling=False;Default Timeout=30";

        var settings = new OrmLiteOptions
        {
            Provider = "sqlite",
            ConnectionString = connectionString
        };

        await using var source =
            SqliteProviderFactory.Instance.CreateDataSource(
                settings, DbLaneKind.Request);

        // Also keeps the shared in-memory database alive.
        await using var holder = new SqliteConnection(connectionString);
        await holder.OpenAsync();

        var contribution = MigrationRuns.Plan(
            "0100_lock_precedence",
            "sqlite",
            new MigrationOptions(
                LockTimeout: TimeSpan.FromSeconds(1),
                StatementTimeout: TimeSpan.FromSeconds(8)),
            "SELECT 1");

        SqliteTransaction? held = null;
        var elapsed = new Stopwatch();

        contribution = MigrationRuns.Before(contribution, () =>
        {
            // Bypass the library gate, as another connection/client can.
            // This happens after the runner's history bootstrap.
            held = holder.BeginTransaction(deferred: false);
            elapsed.Start();
        });

        Exception? error;
        try
        {
            error = await Record.ExceptionAsync(() =>
                MigrationRunner.RunAsync(
                    source, SqliteProvider.Instance, [contribution]));
        }
        finally
        {
            elapsed.Stop();
            held?.Dispose();
        }

        Assert.IsType<SqliteException>(error);

        // One-second lock timeout, with scheduling tolerance.
        // HEAD instead waits approximately the eight-second statement timeout.
        Assert.InRange(
            elapsed.Elapsed,
            TimeSpan.FromMilliseconds(700),
            TimeSpan.FromSeconds(4));

        Assert.Equal(
            0L,
            await MigrationRuns.ScalarAsync(
                holder,
                "SELECT count(*) FROM schema_migrations " +
                "WHERE version = '0100_lock_precedence'"));
    }
}
