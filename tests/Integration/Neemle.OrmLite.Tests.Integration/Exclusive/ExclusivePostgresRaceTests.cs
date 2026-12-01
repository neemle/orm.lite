using Npgsql;

namespace Neemle.OrmLite.Tests.Integration.Exclusive;

// QA finding F1 as a regression test (probe Q2): another session holds the scope's advisory lock, an acquisition is started
// with a Timeout and the other session lets go within a few milliseconds of the Timeout, so that the server grants the
// lock to the acquirer's cancelled command while the client has already given up. Whatever the outcome (granted, or
// TimeoutException), no advisory lock may remain on a session other than the raw one, and the gate must be down. With the
// default pooling the lock used to stay on an idle pooled connection after the TimeoutException.
public sealed class ExclusivePostgresRaceTests
{
    private const long Key = 5715715867062846284;
    private const int Rounds = 120;

    private static async Task<long> ForeignHeldAsync(NpgsqlConnection probe, int rawPid)
    {
        await using var command = probe.CreateCommand();
        command.CommandText = "SELECT count(*) FROM pg_catalog.pg_locks WHERE locktype = 'advisory' AND granted AND objsubid = 1"
            + " AND database = (SELECT oid FROM pg_catalog.pg_database WHERE datname = current_database())"
            + " AND ((classid::bigint << 32) | objid::bigint) = " + Key + " AND pid <> " + rawPid;
        return Convert.ToInt64(await command.ExecuteScalarAsync().Within());
    }

    private static async Task RunAsync(NpgsqlConnection raw, string text)
    {
        await using var command = raw.CreateCommand();
        command.CommandText = text;
        await command.ExecuteNonQueryAsync().Within();
    }

    [SkippableTheory(DisplayName = "a Timeout racing the other session's unlock leaves no advisory lock on a session other than the " +
        "raw one and the gate down, with and without pooling, in 120 seeded rounds")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_timeout_racing_the_unlock_leaks_nothing(bool pooling)
    {
        await using var db = await ExclusiveDatabase.OpenAsync("postgres", options => options.Pooling = pooling);
        await using var raw = (NpgsqlConnection)await db.RawAsync();
        await using var probe = (NpgsqlConnection)await db.RawAsync();
        var port = (IMaintenanceProvider)db.Context.Provider;
        var enter = port.RenderExclusiveEnter()!;
        var exit = port.RenderExclusiveExit()!;
        var random = new Random(7);
        var granted = 0;
        var timedOut = 0;

        for (var round = 0; round < Rounds; round++)
        {
            await RunAsync(raw, enter);
            var timeout = 60 + random.Next(0, 60);
            var jitter = random.Next(-15, 16);
            var acquiring = db.Maintenance.AcquireExclusiveAsync(new ExclusiveRequest { Timeout = TimeSpan.FromMilliseconds(timeout) });
            var release = Task.Run(async () =>
            {
                await Task.Delay(Math.Max(1, timeout + jitter));
                await RunAsync(raw, exit);
            });
            try
            {
                await using var scope = await acquiring.Within();
                granted++;
            }
            catch (TimeoutException)
            {
                timedOut++;
            }
            await release.Within();

            Assert.True(0 == await ForeignHeldAsync(probe, raw.ProcessID),
                $"round {round}: an advisory lock is held by a session other than the raw one after the outcome " +
                $"(pooling={pooling}, timeout={timeout} ms, jitter={jitter} ms)");
            await Waits.ReadCountAsync(db.Context).WaitAsync(TimeSpan.FromSeconds(10));
        }

        Assert.Equal(Rounds, granted + timedOut);
    }
}
