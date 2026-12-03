using Neemle.OrmLite.Tests.Integration.Exclusive;

namespace Neemle.OrmLite.Tests.Integration.Maintenance;

public sealed class SqliteExclusiveMaintenanceDispatchTests
{
    private static readonly TimeSpan CommandTimeout = TimeSpan.FromSeconds(10);

    [Theory]
    [InlineData(MaintenanceOperation.Vacuum)]
    [InlineData(MaintenanceOperation.Analyze)]
    [InlineData(MaintenanceOperation.Reindex)]
    public async Task Scoped_maintenance_returns_its_task_before_the_writer_releases_the_file(
        MaintenanceOperation operation)
    {
        await using var db = await SqliteDatabase.JournalAsync().Within();
        await db.ExecAsync("CREATE TABLE items (id INTEGER PRIMARY KEY, value TEXT)").Within();
        await db.ExecAsync("CREATE INDEX ix_items_value ON items (value)").Within();
        await db.ExecAsync("INSERT INTO items VALUES (1, 'original')").Within();

        var request = new ExclusiveRequest { Timeout = Waits.Bound };
        await using (var scope = await db.Maintenance.AcquireExclusiveAsync(request).Within())
        {
            await using var holder = await db.RawAsync().Within();
            await using var transaction = holder.BeginTransaction(deferred: false);
            await Sql.ExecAsync(holder, "UPDATE items SET value = 'in progress' WHERE id = 1", transaction).Within();

            // Keep the invocation separate from the task it returns so the writer can hold the file until handoff.
            var invocation = Task.Factory.StartNew(() => BeginMaintenance(scope.Maintenance, operation),
                CancellationToken.None, TaskCreationOptions.DenyChildAttach, TaskScheduler.Default);
            bool returnedPending;
            Exception? failure;
            try
            {
                returnedPending = !(await invocation.Within()).IsCompleted;
            }
            finally
            {
                try { await transaction.RollbackAsync().Within(); }
                finally { failure = await Record.ExceptionAsync(() => invocation.Unwrap().Within()); }
            }

            Assert.True(returnedPending, $"{operation} did not return a pending task while the writer held the file.");
            Assert.Null(failure);
        }

        Assert.Equal(1L, await db.LongAsync("SELECT count(*) FROM items WHERE value = 'original'").Within());
        await using var next = await db.Maintenance.AcquireExclusiveAsync(request).Within();
    }

    private static Task BeginMaintenance(OrmMaintenance maintenance, MaintenanceOperation operation) => operation switch
    {
        MaintenanceOperation.Vacuum => VacuumCompletedAsync(maintenance),
        MaintenanceOperation.Analyze => maintenance.AnalyzeAsync(
            new AnalyzeRequest { Table = Sql.Table("items"), Timeout = CommandTimeout }),
        MaintenanceOperation.Reindex => maintenance.ReindexAsync(
            new ReindexRequest { Index = Sql.Index("ix_items_value"), Timeout = CommandTimeout }),
        _ => throw new ArgumentOutOfRangeException(nameof(operation))
    };

    private static async Task VacuumCompletedAsync(OrmMaintenance maintenance)
    {
        var result = await maintenance.VacuumAsync(new VacuumRequest { Timeout = CommandTimeout });
        Assert.Equal(MaintenanceStatus.Completed, result.Status);
    }
}
