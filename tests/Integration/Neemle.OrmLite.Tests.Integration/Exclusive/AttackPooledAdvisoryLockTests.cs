// Provenance (ORML-141, FULL, round 1): reviewer-authored test source, placed unchanged except this header. It FAILS at
// the head of the chain (7604eea) for the stated reason; DEV fixes the implementation and the test must then pass unedited
// (section 803.8: never deleted, never weakened).
using System.Data.Common;
using System.Diagnostics;
using Neemle.OrmLite.Postgres;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.Exclusive;

public sealed class AttackPooledAdvisoryLockTests
{
    private const long Key = 5715715867062846284;

    private sealed class FaultPort(bool uncertainEnter) : ISqlProvider, IMaintenanceProvider
    {
        public string Id => "postgres";

        public CapabilitySet Capabilities => PostgresProvider.Instance.Capabilities;

        public ISerializer CreateSerializer() =>
            PostgresProvider.Instance.CreateSerializer();

        public string? RenderExclusiveEnter() => uncertainEnter
            ? """
              DO $attack$
              BEGIN
                  PERFORM pg_catalog.pg_advisory_lock(5715715867062846284);
                  RAISE EXCEPTION 'injected failure after acquiring the session lock';
              END;
              $attack$;
              """
            : PostgresProvider.Instance.RenderExclusiveEnter();

        public string? RenderExclusiveExit() => uncertainEnter
            ? PostgresProvider.Instance.RenderExclusiveExit()
            : "SELECT 1 / 0";
    }

    private static async Task<long> HeldAsync(DbConnection raw)
    {
        var command = raw.CreateCommand();
        try
        {
            command.CommandTimeout = 2;
            command.CommandText =
                "SELECT count(*) FROM pg_catalog.pg_locks " +
                "WHERE locktype = 'advisory' AND granted AND objsubid = 1 " +
                "AND database = (SELECT oid FROM pg_catalog.pg_database " +
                "WHERE datname = current_database()) " +
                "AND ((classid::bigint << 32) | objid::bigint) = " + Key;
            return Convert.ToInt64(await command.ExecuteScalarAsync().Within());
        }
        finally
        {
            await command.DisposeAsync().AsTask().Within();
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Failed_or_uncertain_lock_cleanup_leaves_no_idle_pooled_lock(
        bool uncertainEnter)
    {
        var db = await ExclusiveDatabase.OpenAsync(
            "postgres", options => options.Pooling = true).Within();

        DbConnection? raw = null;
        ExclusiveScope? scope = null;

        try
        {
            raw = await db.RawAsync().Within();
            var injected = new OrmContext(db.Context.DataSource, new FaultPort(uncertainEnter));
            var request = new ExclusiveRequest { Timeout = TimeSpan.FromSeconds(4) };

            if (uncertainEnter)
            {
                await Assert.ThrowsAnyAsync<DbException>(
                    () => injected.Maintenance.AcquireExclusiveAsync(request).Within())
                    .Within();
            }
            else
            {
                scope = await injected.Maintenance.AcquireExclusiveAsync(request).Within();
                Assert.Equal(1L, await HeldAsync(raw).Within());

                // A repaired implementation may report the exit failure after discarding
                // the connector. The invariant tested here is removal of the session lock.
                _ = await Record.ExceptionAsync(
                    () => scope.DisposeAsync().AsTask().Within()).Within();
            }

            // Allow physical disconnect processing to become visible on the server.
            // No checkout or command is issued on the pool being tested.
            var timer = Stopwatch.StartNew();
            long remaining;
            do
            {
                remaining = await HeldAsync(raw).Within();
                if (remaining == 0) break;
                await Task.Yield();
            }
            while (timer.Elapsed < TimeSpan.FromSeconds(2));

            Assert.Equal(0L, remaining);
        }
        finally
        {
            if (scope is not null)
            {
                _ = await Record.ExceptionAsync(
                    () => scope.DisposeAsync().AsTask().Within()).Within();
            }

            if (raw is not null)
                await raw.DisposeAsync().AsTask().Within();

            await db.DisposeAsync().AsTask().Within();
        }
    }
}
