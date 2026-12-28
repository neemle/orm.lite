// §803 reviewer test of ORML-591 (FULL pass after the point 13 redesign, round 2), admitted as written; the only
// edit is this header.
using System;
using System.Threading.Tasks;
using Neemle.OrmLite;
using Neemle.OrmLite.Postgres;
using Npgsql;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

public sealed class PostgresRunLockSessionSettingsTests
{
    [SkippableTheory]
    [InlineData(0)]
    [InlineData(17)]
    [InlineData(450)]
    public async Task Successful_run_preserves_session_lock_timeout(
        int milliseconds)
    {
        await using var scratch = await Scratch.OpenAsync("postgres");

        var settings = new NpgsqlConnectionStringBuilder(
            scratch.PostgresConnection)
        {
            Pooling = true,
            MaxPoolSize = 1,
            NoResetOnClose = true,
            CommandTimeout = 5,
            Options = FormattableString.Invariant(
                $"-c lock_timeout={milliseconds}ms")
        };

        await using var source =
            NpgsqlDataSource.Create(settings.ConnectionString);

        var before = await ReadSessionAsync(source);

        Assert.Equal(milliseconds, before.Timeout);

        await MigrationRunner.RunAsync(
            source,
            PostgresProvider.Instance,
            Array.Empty<MigrationContribution>());

        var after = await ReadSessionAsync(source);

        Assert.Equal(before.Pid, after.Pid);
        Assert.Equal(before.Timeout, after.Timeout);
    }

    private static async Task<(int Pid, int Timeout)> ReadSessionAsync(
        NpgsqlDataSource source)
    {
        await using var connection =
            await source.OpenConnectionAsync();

        await using var command = new NpgsqlCommand(
            """
            SELECT pg_catalog.pg_backend_pid(),
                   setting::pg_catalog.int4
            FROM pg_catalog.pg_settings
            WHERE name = 'lock_timeout'
            """,
            connection);

        await using var reader = await command.ExecuteReaderAsync();

        Assert.True(await reader.ReadAsync());

        return (reader.GetInt32(0), reader.GetInt32(1));
    }
}
