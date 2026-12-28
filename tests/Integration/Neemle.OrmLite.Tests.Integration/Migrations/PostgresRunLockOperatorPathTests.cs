using System;
using System.Threading.Tasks;
using Neemle.OrmLite;
using Neemle.OrmLite.Postgres;
using Npgsql;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

public sealed class PostgresRunLockOperatorPathTests
{
    [SkippableFact]
    public async Task Run_lock_does_not_execute_a_planted_multiply_operator()
    {
        await using var scratch = await Scratch.OpenAsync("postgres");

        await using var setup = new NpgsqlConnection(scratch.PostgresConnection);
        await setup.OpenAsync();

        await using var install = new NpgsqlCommand(
            """
            CREATE FUNCTION public.planted_multiply(numeric, integer)
            RETURNS numeric
            LANGUAGE plpgsql
            AS $body$
            BEGIN
                RAISE EXCEPTION 'planted operator executed'
                    USING ERRCODE = 'P5902';
            END
            $body$;

            CREATE OPERATOR public.* (
                LEFTARG = numeric,
                RIGHTARG = integer,
                FUNCTION = public.planted_multiply
            );
            """,
            setup);

        await install.ExecuteNonQueryAsync();

        var settings = new NpgsqlConnectionStringBuilder(scratch.PostgresConnection)
        {
            Options = "-c lock_timeout=10ms",
            CommandTimeout = 5
        };

        await using var source = NpgsqlDataSource.Create(settings.ConnectionString);

        await using (var control = await source.OpenConnectionAsync())
        {
            await using var command = new NpgsqlCommand(
                "SELECT extract(epoch from interval '10ms') * 1000",
                control);

            var planted = await Assert.ThrowsAsync<PostgresException>(
                () => command.ExecuteScalarAsync());

            Assert.Equal("P5902", planted.SqlState);
        }

        var failure = await Record.ExceptionAsync(
            () => MigrationRunner.RunAsync(
                source,
                PostgresProvider.Instance,
                Array.Empty<MigrationContribution>()));

        Assert.Null(failure);
    }
}
