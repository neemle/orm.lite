using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Npgsql;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

// ORML-375 AC3: a Like / ILike with an ESCAPE character is correct on a real PostgreSQL, proved by what the server
// answers and not by the text the library writes (that is PostgresBackslashLiteralRenderingTests, ORML-441). The
// escape character and the pattern are written by the library (a backslash makes an E'..' literal); the subjects are
// plain literals typed here, and every expected answer is typed by hand from the LIKE rules of PostgreSQL.
// Two servers: the main one of tests/compose.yaml (PostgreSQL 19, which accepts standard_conforming_strings = on only,
// so the test asserts the 0A000 refusal of off rather than skipping it, as PostgresLiteralTripwireTests does) and the
// postgres-18 service (ORMLITE_TEST_POSTGRES_18), where the same rows run under on and under off and must answer alike.
public sealed class PostgresLikeEscapeBackslashTests
{
    private const char Backslash = '\\';

    private sealed record Row(bool Insensitive, string Subject, string Pattern, char Escape, bool Expected);

    // Subjects hold the text matched; a backslash is the default LIKE escape of PostgreSQL, so the "!" rows are what
    // an omitted ESCAPE clause would get wrong (without the clause a "!" is an ordinary character).
    private static readonly Row[] Rows =
    [
        new(false, "a%c", "a\\%c", Backslash, true),
        new(false, "abc", "a\\%c", Backslash, false),
        new(false, "a_c", "a\\_c", Backslash, true),
        new(false, "abc", "a\\_c", Backslash, false),
        new(false, "a\\c", "a\\\\c", Backslash, true),
        new(false, "a\\\\c", "a\\\\c", Backslash, false),
        new(false, "a\\bc", "a\\\\%", Backslash, true),
        new(false, "abc", "a%c", Backslash, true),
        new(false, "a%c", "a!%c", '!', true),
        new(false, "abc", "a!%c", '!', false),
        new(false, "a!c", "a!!c", '!', true),
        new(false, "a%c", "a'%c", '\'', true),
        new(false, "abc", "a'%c", '\'', false),
        new(false, "A%C", "a\\%c", Backslash, false),
        new(true, "A%C", "a\\%c", Backslash, true),
        new(true, "ABC", "a\\%c", Backslash, false),
        new(true, "A_C", "a\\_c", Backslash, true),
        new(true, "A\\C", "a\\\\c", Backslash, true),
        new(true, "A\\\\C", "a\\\\c", Backslash, false),
        new(true, "A%C", "a!%c", '!', true),
        new(true, "ABC", "a!%c", '!', false),
    ];

    private static string Select(Row row)
    {
        Node subject = new StringLit(row.Subject);
        Node pattern = new StringLit(row.Pattern);
        Node test = row.Insensitive
            ? new ILike(subject, pattern, row.Escape)
            : new Like(subject, pattern, row.Escape);
        return "SELECT " + PostgresProvider.Instance.CreateSerializer().Fragment(test);
    }

    private static async Task<object?> ScalarAsync(NpgsqlConnection connection, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        return await command.ExecuteScalarAsync();
    }

    private static async Task<List<bool>> AnswersAsync(NpgsqlConnection connection)
    {
        var answers = new List<bool>();
        foreach (var row in Rows) answers.Add((bool)(await ScalarAsync(connection, Select(row)))!);
        return answers;
    }

    private static async Task AssertRowsAsync(NpgsqlConnection connection, string setting)
    {
        var answers = await AnswersAsync(connection);
        for (var i = 0; i < Rows.Length; i++)
            Assert.True(Rows[i].Expected == answers[i],
                $"{setting}: row {i} ({(Rows[i].Insensitive ? "ILIKE" : "LIKE")} {Rows[i].Subject} ~ {Rows[i].Pattern} "
                + $"escape {Rows[i].Escape}) expected {Rows[i].Expected}");
    }

    private static async Task<NpgsqlConnection> OpenAsync(string database)
    {
        var connection = new NpgsqlConnection(database);
        await connection.OpenAsync();
        return connection;
    }

    [SkippableFact(DisplayName = "ORML-375 AC3 a Like / ILike escape of a backslash, a quote and a bang answers as "
        + "PostgreSQL's LIKE rules say, with standard_conforming_strings on, and 19 refuses off")]
    public async Task Escape_matches_the_literal_character_with_the_default_setting()
    {
        await using var server = PostgresServer.Require();
        var database = await server.CreateDatabaseAsync();
        await using var connection = await OpenAsync(database);

        Assert.Equal("on", (string)(await ScalarAsync(connection, "SHOW standard_conforming_strings"))!);
        await AssertRowsAsync(connection, "on");

        var version = int.Parse((string)(await ScalarAsync(connection, "SHOW server_version_num"))!,
            System.Globalization.CultureInfo.InvariantCulture);
        if (version >= 190000)
        {
            var refused = await Assert.ThrowsAsync<PostgresException>(() =>
                ScalarAsync(connection, "SET standard_conforming_strings TO off"));
            Assert.Equal("0A000", refused.SqlState);
        }
        else
        {
            await ScalarAsync(connection, "SET standard_conforming_strings TO off");
            await AssertRowsAsync(connection, "off");
        }
    }

    [SkippableFact(DisplayName = "ORML-375 AC3 the same rows answer the same under standard_conforming_strings on and "
        + "off on a server below 19 (the postgres-18 service)")]
    public async Task Escape_answers_alike_under_on_and_off_on_a_server_below_19()
    {
        await using var server = PostgresServer.Require18();
        var database = await server.CreateDatabaseAsync();
        await using var connection = await OpenAsync(database);

        var version = int.Parse((string)(await ScalarAsync(connection, "SHOW server_version_num"))!,
            System.Globalization.CultureInfo.InvariantCulture);
        Assert.InRange(version, 160000, 189999);

        await ScalarAsync(connection, "SET standard_conforming_strings TO on");
        await AssertRowsAsync(connection, "on");
        var on = await AnswersAsync(connection);

        await ScalarAsync(connection, "SET standard_conforming_strings TO off");
        Assert.Equal("off", (string)(await ScalarAsync(connection, "SHOW standard_conforming_strings"))!);
        await AssertRowsAsync(connection, "off");

        Assert.Equal(on, await AnswersAsync(connection));
    }

    // A pattern that ends in the escape character is the server's own error, not something the library avoids: the
    // refusal is asserted by SQLSTATE 22025 (invalid_escape_sequence) on both operators.
    [SkippableFact(DisplayName = "ORML-375 AC3 a pattern ending in the escape character is the server's 22025")]
    public async Task A_pattern_ending_in_the_escape_is_the_servers_error()
    {
        await using var server = PostgresServer.Require();
        var database = await server.CreateDatabaseAsync();
        await using var connection = await OpenAsync(database);

        foreach (var insensitive in new[] { false, true })
        {
            var error = await Assert.ThrowsAsync<PostgresException>(() =>
                ScalarAsync(connection, Select(new Row(insensitive, "ab", "a\\", Backslash, false))));
            Assert.Equal("22025", error.SqlState);
        }
    }
}
