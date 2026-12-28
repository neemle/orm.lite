using System;
using System.Threading.Tasks;
using Neemle.OrmLite;
using Neemle.OrmLite.Postgres;
using Npgsql;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

public sealed class PostgresRunLockQualifiedNamesTests
{
    private const string PlantedOperatorState = "P5902";

    private const string DomainCheckState = "23514";

    private const string LockNotAvailableState = "55P03";

    [SkippableTheory]
    [InlineData("+", "timestamptz", "interval", "timestamptz",
        "SELECT pg_catalog.clock_timestamp() + interval '1s'")]
    [InlineData("-", "timestamptz", "timestamptz", "interval",
        "SELECT pg_catalog.clock_timestamp() - pg_catalog.clock_timestamp()")]
    [InlineData("<", "interval", "interval", "bool", "SELECT interval '1s' < interval '2s'")]
    [InlineData("||", "text", "text", "text", "SELECT 'a'::pg_catalog.text || 'b'")]
    [InlineData("=", "interval", "interval", "bool", "SELECT nullif(interval '1s', interval '0')")]
    public async Task Run_lock_does_not_execute_a_planted_operator(
        string name, string left, string right, string result, string control)
    {
        await using var scratch = await Scratch.OpenAsync("postgres");
        await scratch.ExecuteAsync(PlantedOperator(name, left, right, result));

        await using var source = ShadowedSource(scratch);
        await AssertShadowed(source, control, PlantedOperatorState);

        Assert.Null(await Record.ExceptionAsync(() => RunAsync(source)));
    }

    [SkippableTheory]
    [InlineData("timestamptz", "SELECT pg_catalog.clock_timestamp()::timestamptz")]
    [InlineData("text", "SELECT 1::text")]
    public async Task Run_lock_does_not_use_a_planted_type(string name, string control)
    {
        await using var scratch = await Scratch.OpenAsync("postgres");
        await scratch.ExecuteAsync(
            $"CREATE SCHEMA lock_shadow; CREATE DOMAIN lock_shadow.{name} AS pg_catalog.{name} CHECK (false)");

        await using var source = ShadowedSource(scratch);
        await AssertShadowed(source, control, DomainCheckState);

        Assert.Null(await Record.ExceptionAsync(() => RunAsync(source)));
    }

    [SkippableFact]
    public async Task Run_lock_deadline_does_not_execute_a_planted_comparison()
    {
        await using var scratch = await Scratch.OpenAsync("postgres");
        await scratch.ExecuteAsync(PlantedOperator(">=", "timestamptz", "timestamptz", "bool"));

        await using var holder = new NpgsqlConnection(scratch.PostgresConnection);
        await holder.OpenAsync();
        await using var take = new NpgsqlCommand("SELECT pg_catalog.pg_advisory_lock(727274)", holder);
        await take.ExecuteNonQueryAsync();

        await using var source = ShadowedSource(scratch);
        await AssertShadowed(
            source, "SELECT pg_catalog.clock_timestamp() >= pg_catalog.clock_timestamp()", PlantedOperatorState);

        var failure = await Assert.ThrowsAsync<PostgresException>(() => RunAsync(source));

        Assert.Equal(LockNotAvailableState, failure.SqlState);
    }

    private static string PlantedOperator(string name, string left, string right, string result) =>
        $"""
        CREATE SCHEMA lock_shadow;

        CREATE FUNCTION lock_shadow.planted(pg_catalog.{left}, pg_catalog.{right})
        RETURNS pg_catalog.{result}
        LANGUAGE plpgsql
        AS $body$
        BEGIN
            RAISE EXCEPTION 'planted operator executed'
                USING ERRCODE = '{PlantedOperatorState}';
        END
        $body$;

        CREATE OPERATOR lock_shadow.{name} (
            LEFTARG = pg_catalog.{left},
            RIGHTARG = pg_catalog.{right},
            FUNCTION = lock_shadow.planted
        );
        """;

    private static NpgsqlDataSource ShadowedSource(Scratch scratch) =>
        NpgsqlDataSource.Create(new NpgsqlConnectionStringBuilder(scratch.PostgresConnection)
        {
            SearchPath = "lock_shadow,pg_catalog,public",
            Options = "-c lock_timeout=10ms",
            CommandTimeout = 5
        }.ConnectionString);

    private static async Task AssertShadowed(NpgsqlDataSource source, string control, string state)
    {
        await using var connection = await source.OpenConnectionAsync();
        await using var command = new NpgsqlCommand(control, connection);

        var planted = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteScalarAsync());

        Assert.Equal(state, planted.SqlState);
    }

    private static Task RunAsync(NpgsqlDataSource source) =>
        MigrationRunner.RunAsync(source, PostgresProvider.Instance, Array.Empty<MigrationContribution>());
}
