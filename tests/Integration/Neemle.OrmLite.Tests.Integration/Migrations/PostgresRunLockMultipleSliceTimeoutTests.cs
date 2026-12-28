// §803 reviewer test of ORML-591 (FULL pass after the point 13 redesign, round 2), admitted as written; the only
// edit is this header.
using System;
using System.Diagnostics;
using System.Threading.Tasks;
using Neemle.OrmLite;
using Neemle.OrmLite.Postgres;
using Npgsql;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

public sealed class PostgresRunLockMultipleSliceTimeoutTests
{
    [SkippableFact]
    public async Task Multiple_slices_preserve_original_timeout()
    {
        await using var scratch = await Scratch.OpenAsync("postgres");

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

        var settings = new NpgsqlConnectionStringBuilder(
            scratch.PostgresConnection)
        {
            Pooling = true,
            MaxPoolSize = 1,
            CommandTimeout = 6,
            Options =
                "-c lock_timeout=350ms -c statement_timeout=3s"
        };

        await using var source =
            NpgsqlDataSource.Create(settings.ConnectionString);

        // Keep connection establishment out of the timed operation.
        await using (var warm = await source.OpenConnectionAsync())
        {
            await using var check = new NpgsqlCommand(
                """
                SELECT setting::pg_catalog.int4
                FROM pg_catalog.pg_settings
                WHERE name = 'lock_timeout'
                """,
                warm);

            Assert.Equal(
                350,
                Assert.IsType<int>(await check.ExecuteScalarAsync()));
        }

        try
        {
            var elapsed = Stopwatch.StartNew();

            var failure = await Assert.ThrowsAsync<PostgresException>(
                () => MigrationRunner.RunAsync(
                    source,
                    PostgresProvider.Instance,
                    Array.Empty<MigrationContribution>()));

            elapsed.Stop();

            Assert.Equal("55P03", failure.SqlState);

            Assert.True(
                elapsed.Elapsed >= TimeSpan.FromMilliseconds(300),
                $"The run stopped after {elapsed.Elapsed.TotalMilliseconds:F1} ms.");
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
}
