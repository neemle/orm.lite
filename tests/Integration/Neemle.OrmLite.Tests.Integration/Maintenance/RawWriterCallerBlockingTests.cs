// §803 FULL proposal (ORML-138, FULL pass (fresh, at 06effd2), round 1); placed unchanged.
using System;
using System.Diagnostics;
using System.Threading.Tasks;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.Maintenance;

public sealed class RawWriterCallerBlockingTests
{
    [Theory(Skip = "HELD (§803.8), a standing record of the documented SQLite driver contract (TL ruling 302660ed, owner 6418add0): SQLite's driver runs async commands synchronously and busy-waits up to CommandTimeout, and D15.2 makes maintenance writes behave exactly as ordinary ORM writes, so a writing maintenance call can block its caller under file-lock contention. Never un-skipped; no redesign is owed.")]
    [InlineData("Vacuum")]
    [InlineData("Analyze")]
    [InlineData("Reindex")]
    public async Task File_lock_wait_returns_a_task_before_waiting(
        string operation)
    {
        await using var db =
            await SqliteDatabase.JournalAsync(busyTimeoutSeconds: 1);

        await db.ExecAsync(
            "CREATE TABLE items (id INTEGER PRIMARY KEY, value TEXT)");
        await db.ExecAsync(
            "CREATE INDEX ix_items_value ON items (value)");
        await db.ExecAsync(
            "INSERT INTO items VALUES (1, 'a'), (2, 'b'), (3, 'c')");

        // Warm the selected execution path before measuring.
        await CallAsync(db.Maintenance, operation);

        // This connection bypasses the ORM gate but owns SQLite's
        // write reservation. Other connections can still open/read.
        await using var holder = await db.RawAsync();
        await using var transaction =
            holder.BeginTransaction(deferred: false);

        await Sql.ExecAsync(
            holder,
            "UPDATE items SET value = value WHERE id = 1",
            transaction);

        var watch = Stopwatch.StartNew();
        var pending = CallAsync(db.Maintenance, operation);
        var invocationTime = watch.Elapsed;

        var failure =
            await Assert.ThrowsAsync<SqliteException>(() => pending);

        await transaction.RollbackAsync();

        // Also ensure the failed operation released its resources.
        await CallAsync(db.Maintenance, operation);

        Assert.Equal(5, failure.SqliteErrorCode);
        Assert.True(
            invocationTime < TimeSpan.FromMilliseconds(250),
            $"{operation} took {invocationTime.TotalMilliseconds:N0} ms " +
            "before returning its task.");
    }

    private static Task CallAsync(
        OrmMaintenance maintenance, string operation)
    {
        var timeout = TimeSpan.FromSeconds(1);

        return operation switch
        {
            "Vacuum" => maintenance.VacuumAsync(
                new VacuumRequest { Timeout = timeout }),

            "Analyze" => maintenance.AnalyzeAsync(
                new AnalyzeRequest
                {
                    Table = Sql.Table("items"),
                    Timeout = timeout
                }),

            "Reindex" => maintenance.ReindexAsync(
                new ReindexRequest
                {
                    Index = Sql.Index("ix_items_value"),
                    Timeout = timeout
                }),

            _ => throw new ArgumentOutOfRangeException(nameof(operation))
        };
    }
}
