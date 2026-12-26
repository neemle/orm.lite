using System;
using System.Threading.Tasks;
using Neemle.OrmLite;
using Neemle.OrmLite.Postgres;
using Npgsql;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

public sealed class PostgresRunLockTimeoutTests
{
    private const string LocalDatabase =
        "Host=127.0.0.1;Port=5432;Database=orm_lite_test;"
        + "Username=postgres;Pooling=false;SSL Mode=Disable;"
        + "Timeout=5;Command Timeout=5";

    [Fact]
    public async Task Run_lock_honors_a_session_timeout_below_100ms()
    {
        await using var holder = new NpgsqlConnection(LocalDatabase);
        await holder.OpenAsync();

        await using var take = new NpgsqlCommand(
            "SELECT pg_catalog.pg_try_advisory_lock(727274)",
            holder);

        Assert.True(Assert.IsType<bool>(
            await take.ExecuteScalarAsync()));

        try
        {
            var settings = new NpgsqlConnectionStringBuilder(
                LocalDatabase)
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
