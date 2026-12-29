// §803 reviewer test of ORML-591 (FULL, round 1), admitted as written; the only edits are this header and the
// wiring to the project fixture (a scratch database in place of a fixed local connection string).
using System;
using System.Threading.Tasks;
using Neemle.OrmLite;
using Neemle.OrmLite.Postgres;
using Npgsql;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

public sealed class PostgresRunLockTimeoutTests
{
    [SkippableFact]
    public async Task Run_lock_honors_a_session_timeout_below_100ms()
    {
        await using var scratch = await Scratch.OpenAsync("postgres");
        var database = new NpgsqlConnectionStringBuilder(scratch.PostgresConnection)
            { Timeout = 5, CommandTimeout = 5 }.ConnectionString;

        await using var holder = new NpgsqlConnection(database);
        await holder.OpenAsync();

        await using var take = new NpgsqlCommand(
            "SELECT pg_catalog.pg_try_advisory_lock(727274)",
            holder);

        Assert.True(Assert.IsType<bool>(
            await take.ExecuteScalarAsync()));

        try
        {
            var settings = new NpgsqlConnectionStringBuilder(
                database)
            {
                Options =
                    "-c lock_timeout=1ms -c statement_timeout=50ms"
            };

            await using var source =
                NpgsqlDataSource.Create(settings.ConnectionString);

            // Establish the server's behavior independently.
            await using (var control =
                await source.OpenConnectionAsync())
            {
                await using var wait = new NpgsqlCommand(
                    "SELECT pg_catalog.pg_advisory_lock(727274)",
                    control);

                var baseline =
                    await Assert.ThrowsAsync<PostgresException>(
                        () => wait.ExecuteNonQueryAsync());

                Assert.Equal("55P03", baseline.SqlState);
            }

            var failure =
                await Assert.ThrowsAsync<PostgresException>(
                    () => MigrationRunner.RunAsync(
                        source,
                        PostgresProvider.Instance,
                        Array.Empty<MigrationContribution>()));

            Assert.Equal("55P03", failure.SqlState);
        }
        finally
        {
            await using var release = new NpgsqlCommand(
                "SELECT pg_catalog.pg_advisory_unlock(727274)",
                holder);

            await release.ExecuteNonQueryAsync();
        }
    }
}
