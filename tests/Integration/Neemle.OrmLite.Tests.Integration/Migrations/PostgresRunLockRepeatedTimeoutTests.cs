// §803 reviewer test of ORML-591 (FULL pass after the point 13 redesign, round 2), admitted as written; the only
// edit is this header.
using System;
using System.Threading.Tasks;
using Neemle.OrmLite;
using Neemle.OrmLite.Postgres;
using Npgsql;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

public sealed class PostgresRunLockRepeatedTimeoutTests
{
    [SkippableFact]
    public async Task Repeated_timeouts_reuse_one_healthy_backend()
    {
        await using var scratch = await Scratch.OpenAsync("postgres");

        var settings = new NpgsqlConnectionStringBuilder(
            scratch.PostgresConnection)
        {
            Pooling = true,
            MaxPoolSize = 1,
            Timeout = 5,
            CommandTimeout = 5,
            Options =
                "-c lock_timeout=230ms -c statement_timeout=3s"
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

        var originalPid = await BackendAsync(source);

        try
        {
            for (var attempt = 0; attempt < 4; attempt++)
            {
                var failure =
                    await Assert.ThrowsAsync<PostgresException>(
                        () => MigrationRunner.RunAsync(
                            source,
                            PostgresProvider.Instance,
                            Array.Empty<MigrationContribution>()));

                Assert.Equal("55P03", failure.SqlState);

                Assert.Equal(
                    originalPid,
                    await BackendAsync(source));
            }
        }
        finally
        {
            await using var release = new NpgsqlCommand(
                "SELECT pg_catalog.pg_advisory_unlock(727274)",
                holder);

            Assert.True(Assert.IsType<bool>(
                await release.ExecuteScalarAsync()));
        }

        await MigrationRunner.RunAsync(
            source,
            PostgresProvider.Instance,
            Array.Empty<MigrationContribution>());

        Assert.Equal(originalPid, await BackendAsync(source));

        await using var verify = new NpgsqlCommand(
            "SELECT pg_catalog.pg_try_advisory_lock(727274)",
            holder);

        Assert.True(Assert.IsType<bool>(
            await verify.ExecuteScalarAsync()));
    }

    private static async Task<int> BackendAsync(
        NpgsqlDataSource source)
    {
        await using var connection =
            await source.OpenConnectionAsync();

        await using var command = new NpgsqlCommand(
            "SELECT pg_catalog.pg_backend_pid()",
            connection);

        return Assert.IsType<int>(
            await command.ExecuteScalarAsync());
    }
}
