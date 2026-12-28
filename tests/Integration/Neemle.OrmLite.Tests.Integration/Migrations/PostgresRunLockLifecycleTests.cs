// §803 reviewer test of ORML-591 (new FULL pass after the point 13 redesign, round 1), admitted as written; the only
// edit is this header.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;
using Neemle.OrmLite;
using Neemle.OrmLite.Postgres;
using Npgsql;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

public sealed class PostgresRunLockLifecycleTests
{
    [SkippableFact]
    public async Task Waiting_run_uses_one_backend_and_short_transactions()
    {
        await using var scratch = await Scratch.OpenAsync("postgres");

        var settings = new NpgsqlConnectionStringBuilder(
            scratch.PostgresConnection)
        {
            Options = "-c lock_timeout=0",
            CommandTimeout = 10,
            Pooling = true,
            MaxPoolSize = 1
        };

        await using var source =
            NpgsqlDataSource.Create(settings.ConnectionString);

        await using var holder =
            new NpgsqlConnection(scratch.PostgresConnection);

        await holder.OpenAsync();

        await using (var take = new NpgsqlCommand(
            "SELECT pg_catalog.pg_try_advisory_lock(727274)",
            holder))
        {
            Assert.True(Assert.IsType<bool>(
                await take.ExecuteScalarAsync()));
        }

        var run = MigrationRunner.RunAsync(
            source,
            PostgresProvider.Instance,
            Array.Empty<MigrationContribution>());

        async Task ObserveAndReleaseAsync()
        {
            try
            {
                var transactions = new HashSet<string>();
                int? backend = null;
                var elapsed = Stopwatch.StartNew();

                while (elapsed.Elapsed < TimeSpan.FromSeconds(5))
                {
                    if (run.IsCompleted)
                    {
                        await run;
                        Assert.Fail("Run completed while the lock was held.");
                    }

                    await using (var observe = new NpgsqlCommand(
                        """
                        SELECT pid, virtualtransaction
                        FROM pg_catalog.pg_locks
                        WHERE locktype = 'advisory'
                          AND database = (
                              SELECT oid
                              FROM pg_catalog.pg_database
                              WHERE datname = pg_catalog.current_database()
                          )
                          AND classid = 0
                          AND objid = 727274
                          AND objsubid = 1
                          AND mode = 'ExclusiveLock'
                          AND NOT granted
                          AND pid <> pg_catalog.pg_backend_pid()
                        """,
                        holder))
                    {
                        await using var reader =
                            await observe.ExecuteReaderAsync();

                        if (await reader.ReadAsync())
                        {
                            var pid = reader.GetInt32(0);
                            var transaction = reader.GetString(1);

                            backend ??= pid;
                            Assert.Equal(backend.Value, pid);

                            transactions.Add(transaction);

                            Assert.False(await reader.ReadAsync());
                        }
                    }

                    if (transactions.Count >= 3)
                        break;

                    await Task.Delay(10);
                }

                Assert.True(
                    transactions.Count >= 3,
                    $"Observed {transactions.Count} waiting transactions.");

                Assert.False(run.IsCompleted);
            }
            finally
            {
                await using var release = new NpgsqlCommand(
                    "SELECT pg_catalog.pg_advisory_unlock(727274)",
                    holder);

                Assert.True(Assert.IsType<bool>(
                    await release.ExecuteScalarAsync()));
            }
        }

        await Task.WhenAll(run, ObserveAndReleaseAsync());

        await using var verify = new NpgsqlCommand(
            "SELECT pg_catalog.pg_try_advisory_lock(727274)",
            holder);

        Assert.True(Assert.IsType<bool>(
            await verify.ExecuteScalarAsync()));
    }
}
