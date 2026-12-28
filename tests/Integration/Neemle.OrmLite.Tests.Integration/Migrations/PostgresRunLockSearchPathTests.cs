// §803 reviewer test of ORML-591 (FULL, round 2), admitted as written; the only edit is this header.
using System;
using System.Threading.Tasks;
using Neemle.OrmLite;
using Neemle.OrmLite.Postgres;
using Npgsql;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

public sealed class PostgresRunLockSearchPathTests
{
    [SkippableFact]
    public async Task Run_lock_does_not_execute_shadowed_ceil()
    {
        await using var scratch = await Scratch.OpenAsync("postgres");

        await using var setup =
            new NpgsqlConnection(scratch.PostgresConnection);
        await setup.OpenAsync();

        await using var install = new NpgsqlCommand(
            """
            CREATE SCHEMA lock_shadow;

            CREATE FUNCTION lock_shadow.ceil(numeric)
            RETURNS numeric
            LANGUAGE plpgsql
            AS $body$
            BEGIN
                RAISE EXCEPTION 'shadowed ceil executed'
                    USING ERRCODE = 'P5901';
            END
            $body$;

            CREATE FUNCTION lock_shadow.ceil(double precision)
            RETURNS double precision
            LANGUAGE plpgsql
            AS $body$
            BEGIN
                RAISE EXCEPTION 'shadowed ceil executed'
                    USING ERRCODE = 'P5901';
            END
            $body$;
            """,
            setup);

        await install.ExecuteNonQueryAsync();

        var settings = new NpgsqlConnectionStringBuilder(
            scratch.PostgresConnection)
        {
            SearchPath = "lock_shadow,pg_catalog,public",
            Options = "-c lock_timeout=10ms",
            CommandTimeout = 5
        };

        await using var source =
            NpgsqlDataSource.Create(settings.ConnectionString);

        await using (var control = await source.OpenConnectionAsync())
        {
            await using var command = new NpgsqlCommand(
                """
                SELECT pg_catalog.ceil(
                    extract(epoch from interval '10ms') * 1000
                )
                """,
                control);

            Assert.Equal(
                10m,
                Convert.ToDecimal(await command.ExecuteScalarAsync()));
        }

        var failure = await Record.ExceptionAsync(
            () => MigrationRunner.RunAsync(
                source,
                PostgresProvider.Instance,
                Array.Empty<MigrationContribution>()));

        Assert.Null(failure);
    }
}
