using Neemle.OrmLite.Tests.Integration.Exclusive;

namespace Neemle.OrmLite.Tests.Integration.Maintenance;

// VACUUM, ANALYZE and REINDEX on the built-in SQLite provider leave the calling context for the thread pool before any
// I/O (ORML-305). A caller whose SynchronizationContext is never pumped distinguishes that noncapturing hop from
// Task.Yield: a yield would post its continuation back to the caller's context and the call would never finish, while
// the hop never posts at all.
public sealed class SqliteMaintenanceCallerContextTests
{
    private static readonly TimeSpan Finished = TimeSpan.FromSeconds(8);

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

    private static Task BeginMaintenance(OrmMaintenance maintenance, MaintenanceOperation operation) => operation switch
    {
        MaintenanceOperation.Vacuum => maintenance.VacuumAsync(),
        MaintenanceOperation.Analyze => maintenance.AnalyzeAsync(new AnalyzeRequest { Table = Sql.Table("items") }),
        MaintenanceOperation.Reindex => maintenance.ReindexAsync(new ReindexRequest { Index = Sql.Index("ix_items_value") }),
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
