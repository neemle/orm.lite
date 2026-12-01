using System.Data.Common;
using Npgsql;

namespace Neemle.OrmLite.Tests.Integration.Exclusive;

// D14B: the scope runs on a dedicated session that is never one of the context's pooled connections, and the session ends
// with the scope, so an advisory lock cannot outlive it however the commands ended. The context is opened with the
// default pooling (Pooling true), the configuration in which a pooled session kept the lock.
public sealed class ExclusivePostgresSessionTests
{
    private const long Key = 5715715867062846284;

    private static async Task<object?> ScalarAsync(DbConnection connection, string text)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = text;
        return await command.ExecuteScalarAsync().Within();
    }

    private static async Task<int?> LockHolderAsync(DbConnection probe) =>
        await ScalarAsync(probe, "SELECT pid FROM pg_catalog.pg_locks WHERE locktype = 'advisory' AND granted AND objsubid = 1"
            + " AND database = (SELECT oid FROM pg_catalog.pg_database WHERE datname = current_database())"
            + " AND ((classid::bigint << 32) | objid::bigint) = " + Key) as int?;

    [SkippableFact(DisplayName = "with Pooling true the scope's backend is not one the lane pool serves, and it no longer exists on " +
        "the server after DisposeAsync, with the lock gone")]
    public async Task The_scope_session_is_its_own_and_ends_with_the_scope()
    {
        await using var db = await ExclusiveDatabase.OpenAsync("postgres", options => options.Pooling = true);
        await using var probe = await db.RawAsync();

        var pooled = new List<DbConnection>();
        var servedPids = new HashSet<int>();
        try
        {
            for (var i = 0; i < 6; i++)
            {
                var connection = await db.Context.DataSource.OpenConnectionAsync().AsTask().Within();
                pooled.Add(connection);
                servedPids.Add(Convert.ToInt32(await ScalarAsync(connection, "SELECT pg_backend_pid()")));
            }
        }
        finally
        {
            foreach (var connection in pooled) await connection.DisposeAsync();
        }

        var scope = await db.Maintenance.AcquireExclusiveAsync(new ExclusiveRequest { Timeout = TimeSpan.FromSeconds(20) }).Within();
        var scopePid = await LockHolderAsync(probe);
        Assert.NotNull(scopePid);
        Assert.DoesNotContain(scopePid!.Value, servedPids);

        await scope.DisposeAsync();

        var gone = false;
        for (var attempt = 0; attempt < 200 && !gone; attempt++)
        {
            gone = Convert.ToInt64(await ScalarAsync(probe, "SELECT count(*) FROM pg_catalog.pg_stat_activity WHERE pid = " + scopePid)) == 0;
            if (!gone) await Task.Delay(25);
        }

        Assert.True(gone, "the scope's backend " + scopePid + " still exists after DisposeAsync");
        Assert.Null(await LockHolderAsync(probe));
    }

    [SkippableFact(DisplayName = "the pooled lane connections are untouched by a scope: the pool keeps serving the same backends after it")]
    public async Task The_pool_is_not_consumed_by_the_scope()
    {
        await using var db = await ExclusiveDatabase.OpenAsync("postgres", options => options.Pooling = true);
        var before = await PidAsync(db);

        await using (await db.Maintenance.AcquireExclusiveAsync(new ExclusiveRequest { Timeout = TimeSpan.FromSeconds(20) }).Within())
        {
        }

        Assert.Equal(before, await PidAsync(db));
    }

    private static async Task<int> PidAsync(ExclusiveDatabase db)
    {
        await using var connection = await db.Context.DataSource.OpenConnectionAsync().AsTask().Within();
        return Convert.ToInt32(await ScalarAsync(connection, "SELECT pg_backend_pid()"));
    }
}
