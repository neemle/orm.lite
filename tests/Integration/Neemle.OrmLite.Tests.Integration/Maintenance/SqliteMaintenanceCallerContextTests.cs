using System.Diagnostics;
using Microsoft.Data.Sqlite;
using Neemle.OrmLite.Tests.Integration.Exclusive;

namespace Neemle.OrmLite.Tests.Integration.Maintenance;

// VACUUM, ANALYZE and REINDEX on the built-in SQLite provider leave the calling context for the thread pool before any
// I/O (ORML-305). A caller whose SynchronizationContext is never pumped distinguishes that noncapturing hop from
// Task.Yield: a yield would post its continuation back to the caller's context and the call would never finish, while
// the hop never posts at all.
public sealed class SqliteMaintenanceCallerContextTests
{
    private static readonly TimeSpan Finished = TimeSpan.FromSeconds(8);

    private static readonly TimeSpan CommandTimeout = TimeSpan.FromSeconds(1);

    [Theory]
    [InlineData(MaintenanceOperation.Vacuum)]
    [InlineData(MaintenanceOperation.Analyze)]
    [InlineData(MaintenanceOperation.Reindex)]
    public async Task An_owned_call_finishes_while_the_callers_context_is_never_pumped(MaintenanceOperation operation)
    {
        await using var db = await SqliteDatabase.JournalAsync().Within();
        await SeedAsync(db);

        await AssertFinishesWithoutThePumpAsync(db.Maintenance, operation);
    }

    [Theory]
    [InlineData(MaintenanceOperation.Vacuum)]
    [InlineData(MaintenanceOperation.Analyze)]
    [InlineData(MaintenanceOperation.Reindex)]
    public async Task A_scoped_call_finishes_while_the_callers_context_is_never_pumped(MaintenanceOperation operation)
    {
        await using var db = await SqliteDatabase.JournalAsync().Within();
        await SeedAsync(db);
        await using var scope = await db.Maintenance.AcquireExclusiveAsync(
            new ExclusiveRequest { Timeout = Waits.Bound }).Within();

        await AssertFinishesWithoutThePumpAsync(scope.Maintenance, operation);
    }

    // The two tests above finish without any contention, so a call with no hop at all would finish too. With another
    // connection holding the write reservation, the call returns to the unpumped caller at once only because it left
    // the caller first, and the driver's own busy failure (a diagnosed command that failed, not the writer gate's
    // refusal, which runs no command) reaches the awaited task.
    [Theory]
    [InlineData(MaintenanceOperation.Vacuum)]
    [InlineData(MaintenanceOperation.Analyze)]
    [InlineData(MaintenanceOperation.Reindex)]
    public async Task An_owned_call_returns_to_an_unpumped_caller_at_once_while_the_file_is_locked(
        MaintenanceOperation operation)
    {
        await using var db = await SqliteDatabase.JournalAsync(busyTimeoutSeconds: 1).Within();
        await SeedAsync(db);
        await BeginMaintenance(db.Maintenance, operation, tableScope: false).Within();
        var warmed = db.Sink.Maintenance.Count;

        await using var holder = await db.RawAsync().Within();
        await using var transaction = holder.BeginTransaction(deferred: false);
        await Sql.ExecAsync(holder, "UPDATE items SET value = value WHERE id = 1", transaction).Within();

        var context = new NeverPumpedContext();
        var watch = Stopwatch.StartNew();
        var pending = InvokeUnder(
            context, () => BeginMaintenance(db.Maintenance, operation, tableScope: false));
        var invocation = watch.Elapsed;

        var failure = await Assert.ThrowsAsync<SqliteException>(() => pending.WaitAsync(Finished));
        await transaction.RollbackAsync().Within();

        Assert.Equal(5, failure.SqliteErrorCode);
        Assert.True(invocation < TimeSpan.FromMilliseconds(250),
            $"{operation} took {invocation.TotalMilliseconds:N0} ms before returning its task.");
        Assert.Equal(0, context.Posts);
        Assert.Contains(db.Sink.Maintenance.Skip(warmed),
            statement => statement.Error is SqliteException { SqliteErrorCode: 5 });
        await BeginMaintenance(db.Maintenance, operation, tableScope: false).Within();
    }

    // ORML-364, ORML-365: a table-scope call takes the write reservation at its BEGIN (the guarded transaction). With
    // another connection holding it, the call still returns to the unpumped caller at once and the driver's busy
    // failure reaches the task; the refusal is raised at the BEGIN, which is no Maintenance event, so none is reported,
    // and the same call succeeds once the lock is gone.
    [Theory]
    [InlineData(MaintenanceOperation.Analyze)]
    [InlineData(MaintenanceOperation.Reindex)]
    public async Task A_guarded_call_returns_to_an_unpumped_caller_at_once_while_the_file_is_locked(
        MaintenanceOperation operation)
    {
        await using var db = await SqliteDatabase.JournalAsync(busyTimeoutSeconds: 1).Within();
        await SeedAsync(db);
        await BeginGuarded(db.Maintenance, operation).Within();
        var warmed = db.Sink.All.Count;

        await using var holder = await db.RawAsync().Within();
        await using var transaction = holder.BeginTransaction(deferred: false);
        await Sql.ExecAsync(holder, "UPDATE items SET value = value WHERE id = 1", transaction).Within();

        var context = new NeverPumpedContext();
        var watch = Stopwatch.StartNew();
        var pending = InvokeUnder(context, () => BeginGuarded(db.Maintenance, operation));
        var invocation = watch.Elapsed;

        var failure = await Assert.ThrowsAsync<SqliteException>(() => pending.WaitAsync(Finished));
        await transaction.RollbackAsync().Within();

        Assert.Equal(5, failure.SqliteErrorCode);
        Assert.True(invocation < TimeSpan.FromMilliseconds(250),
            $"{operation} took {invocation.TotalMilliseconds:N0} ms before returning its task.");
        Assert.Equal(0, context.Posts);
        Assert.Equal(warmed, db.Sink.All.Count);
        await BeginGuarded(db.Maintenance, operation).Within();
        Assert.Equal(warmed + 1, db.Sink.All.Count);
    }

    private static Task BeginGuarded(OrmMaintenance maintenance, MaintenanceOperation operation) => operation switch
    {
        MaintenanceOperation.Analyze => maintenance.AnalyzeAsync(
            new AnalyzeRequest { Table = Sql.Table("items"), Timeout = CommandTimeout }),
        _ => maintenance.ReindexAsync(new ReindexRequest { Table = Sql.Table("items"), Timeout = CommandTimeout }),
    };

    private static async Task SeedAsync(SqliteDatabase db)
    {
        await db.ExecAsync("CREATE TABLE items (id INTEGER PRIMARY KEY, value TEXT)").Within();
        await db.ExecAsync("CREATE INDEX ix_items_value ON items (value)").Within();
        await db.ExecAsync("INSERT INTO items VALUES (1, 'a'), (2, 'b')").Within();
    }

    private static async Task AssertFinishesWithoutThePumpAsync(OrmMaintenance maintenance, MaintenanceOperation operation)
    {
        var context = new NeverPumpedContext();
        var pending = InvokeUnder(context, () => BeginMaintenance(maintenance, operation));

        // Not Within(): the margin is short on purpose, a yield back to the caller would wait for ever.
        await pending.WaitAsync(Finished);

        Assert.Equal(0, context.Posts);
    }

    // The synchronous part of the call runs with the context current, so a captured context would be this one; the
    // context is restored before the caller awaits anything.
    private static Task InvokeUnder(SynchronizationContext context, Func<Task> call)
    {
        var previous = SynchronizationContext.Current;
        SynchronizationContext.SetSynchronizationContext(context);
        try
        {
            return call();
        }
        finally
        {
            SynchronizationContext.SetSynchronizationContext(previous);
        }
    }

    private static Task BeginMaintenance(
        OrmMaintenance maintenance, MaintenanceOperation operation, bool tableScope = true) => operation switch
    {
        MaintenanceOperation.Vacuum => maintenance.VacuumAsync(new VacuumRequest { Timeout = CommandTimeout }),
        MaintenanceOperation.Analyze => maintenance.AnalyzeAsync(
            new AnalyzeRequest { Table = tableScope ? Sql.Table("items") : null, Timeout = CommandTimeout }),
        MaintenanceOperation.Reindex => maintenance.ReindexAsync(
            new ReindexRequest { Index = Sql.Index("ix_items_value"), Timeout = CommandTimeout }),
        _ => throw new ArgumentOutOfRangeException(nameof(operation))
    };

    // A context that takes every post and never runs it.
    private sealed class NeverPumpedContext : SynchronizationContext
    {
        private int _posts;

        internal int Posts => Volatile.Read(ref _posts);

        public override void Post(SendOrPostCallback d, object? state) => Interlocked.Increment(ref _posts);

        public override void Send(SendOrPostCallback d, object? state) =>
            throw new InvalidOperationException("the caller's context is never entered synchronously.");
    }
}
