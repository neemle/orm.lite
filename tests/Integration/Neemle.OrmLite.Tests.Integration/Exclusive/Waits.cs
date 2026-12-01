using System.Data.Common;

namespace Neemle.OrmLite.Tests.Integration.Exclusive;

// The bounds and signals of the exclusive tests: every wait has a bound, a pending call is watched for a margin, and a
// read started "after the acquisition began" is found without a sleep.
internal static class Waits
{
    internal static readonly TimeSpan Bound = TimeSpan.FromSeconds(20);

    internal static readonly TimeSpan Margin = TimeSpan.FromMilliseconds(400);

    internal static Task<T> Within<T>(this Task<T> task) => task.WaitAsync(Bound);

    internal static Task Within(this Task task) => task.WaitAsync(Bound);

    internal static async Task StaysPending(Task task)
    {
        await Assert.ThrowsAsync<TimeoutException>(() => task.WaitAsync(Margin));
        Assert.False(task.IsCompleted);
    }

    internal static async Task ExecAsync(DbConnection connection, string sql, DbTransaction? transaction = null)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    internal static async Task<long> ReadCountAsync(OrmContext context, CancellationToken ct = default)
    {
        await using var connection = await context.DataSource.OpenConnectionAsync(ct);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT count(*) FROM it_join_authors";
        return Convert.ToInt64(await command.ExecuteScalarAsync(ct));
    }

    // The read of a flow that starts after the acquisition began, found without a sleep as a synchronisation: probes are
    // opened one after the other; one that completes within the margin was admitted before the gate was raised, so it
    // is closed at once (it held a ticket the acquisition was waiting for) and the next is tried; the first one that
    // is still pending after the margin is at the gate (a connection opens in far less than the margin).
    internal static async Task<Task<DbConnection>> ReaderAtTheGateAsync(OrmContext context)
    {
        var deadline = System.Diagnostics.Stopwatch.StartNew();
        while (true)
        {
            Assert.True(deadline.Elapsed < Bound, "every read was admitted: the gate was never raised");
            var probe = context.DataSource.OpenConnectionAsync().AsTask();
            var first = await Task.WhenAny(probe, Task.Delay(Margin)).Within();
            if (first != probe) return probe;
            await (await probe).DisposeAsync();
        }
    }
}
