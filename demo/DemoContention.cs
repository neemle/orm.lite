using Neemle.OrmLite;
using Neemle.OrmLite.Nodes;
using Npgsql;

namespace OrmLiteDemo;

internal static class DemoContention
{
    internal static readonly TimeSpan Bound = TimeSpan.FromSeconds(10);

    internal static async Task<Task> StartAsync(Func<Action, Task> contend)
    {
        var reached = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var contender = Task.Run(() => contend(() => reached.TrySetResult()));
        await Task.WhenAny(reached.Task, contender).WaitAsync(Bound);
        return contender;
    }

    internal static async Task<bool> StaysAsync(Task contender) =>
        await Task.WhenAny(contender, Task.Delay(TimeSpan.FromSeconds(1))) != contender;

    internal static async Task<bool> SeesLockWaitAsync(OrmContext db)
    {
        var database = new NpgsqlConnectionStringBuilder(db.DataSource.ConnectionString).Database!;
        var waiting = new Where([
            new Compare(CompareOp.Equal, new ColumnRef("datname"), new Param(0, database)),
            new Compare(CompareOp.Equal, new ColumnRef("wait_event_type"), new Param(1, "Lock")),
        ]);
        var count = new Select([new Call(Fn.Count, [new Star()])], new TableRef("pg_stat_activity"), waiting);
        var deadline = DateTime.UtcNow + Bound;
        while (DateTime.UtcNow < deadline)
        {
            if (await db.ScalarAsync<long>(count).WaitAsync(Bound) > 0) return true;
            await Task.Delay(50);
        }

        return false;
    }
}
