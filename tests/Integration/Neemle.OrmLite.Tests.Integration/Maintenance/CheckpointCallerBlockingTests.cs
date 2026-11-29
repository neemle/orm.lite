// §803 FULL proposal (ORML-137, FULL pass, round 1); placed unchanged.
using System;
using System.Diagnostics;
using System.Threading.Tasks;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.Maintenance;

public sealed class CheckpointCallerBlockingTests
{
    [Fact]
    public async Task Busy_checkpoint_should_return_a_task_before_waiting()
    {
        await using var db =
            await SqliteDatabase.WalAsync(busyTimeoutSeconds: 1);

        await db.ExecAsync(
            "CREATE TABLE items (id INTEGER PRIMARY KEY, value TEXT)");
        await db.ExecAsync(
            "INSERT INTO items (value) VALUES ('before')");

        await using var reader = await db.RawAsync();
        await using var snapshot =
            reader.BeginTransaction(deferred: true);

        await using (var command = reader.CreateCommand())
        {
            command.Transaction = snapshot;
            command.CommandText = "SELECT count(*) FROM items";
            await command.ExecuteScalarAsync();
        }

        await db.ExecAsync(
            "INSERT INTO items (value) VALUES ('after')");

        var watch = Stopwatch.StartNew();
        var pending = db.Maintenance.CheckpointAsync(
            new CheckpointRequest
            {
                Timeout = TimeSpan.FromSeconds(1)
            });
        var invocationTime = watch.Elapsed;

        var result = await pending;
        await snapshot.RollbackAsync();

        Assert.Equal(MaintenanceStatus.Busy, result.Status);
        Assert.True(
            invocationTime < TimeSpan.FromMilliseconds(250),
            $"Returning the task took {invocationTime.TotalMilliseconds:N0} ms.");
    }
}
