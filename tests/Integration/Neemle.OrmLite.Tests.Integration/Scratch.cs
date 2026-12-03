using Microsoft.Data.Sqlite;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Npgsql;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration;

// One fresh database per test: a SQLite file in a new temporary directory, or a new PostgreSQL database on the server
// ORMLITE_TEST_POSTGRES names (tests/compose.yaml starts one). Disposing drops it. Without the variable a PostgreSQL
// test skips, and the CI skip gate fails the run for it.
internal sealed class Scratch : IAsyncDisposable
{
    public const string Variable = "ORMLITE_TEST_POSTGRES";

    private string? _directory;
    private string? _database;
    private string? _server;

    public OrmContext Db { get; private set; } = null!;

    public string Provider { get; private set; } = "";

    public string SqlitePath => Path.Combine(_directory!, "it.db");

    public string PostgresConnection { get; private set; } = "";

    public static async Task<Scratch> OpenAsync(string provider, bool widenSqlite = false)
    {
        var scratch = new Scratch { Provider = provider };
        if (provider == "sqlite")
        {
            SqliteProviderFactory.Register();
            scratch._directory = Directory.CreateTempSubdirectory("ormlite-it-").FullName;
            var options = new OrmLiteOptions { Provider = "sqlite", Path = scratch.SqlitePath, Pooling = false };
            // The admission queue (ORML-142) shares one limit per database and the first context to open it states it, so a
            // harness whose second context holds a unit and asks again (DataOpDb) must open this one wide too.
            scratch.Db = await (widenSqlite ? IntegrationAdmission.OpenAsync(options) : OrmLite.OpenAsync(options));
            return scratch;
        }
        scratch._server = Environment.GetEnvironmentVariable(Variable);
        Skip.If(string.IsNullOrWhiteSpace(scratch._server), "set " + Variable + " to run the PostgreSQL half");
        PostgresProviderFactory.Register();
        scratch._database = "ormlite_it_" + Guid.NewGuid().ToString("N");
        await scratch.AdminAsync("CREATE DATABASE \"" + scratch._database + "\"");
        scratch.PostgresConnection = new NpgsqlConnectionStringBuilder(scratch._server)
            { Database = scratch._database, Pooling = false }.ConnectionString;
        scratch.Db = await OrmLite.OpenAsync(
            new OrmLiteOptions { Provider = "postgres", ConnectionString = scratch.PostgresConnection });
        return scratch;
    }

    // An independent oracle: reads the database with the driver directly, not through the library.
    public async Task<string?> ScalarAsync(string sql)
    {
        if (Provider == "sqlite")
        {
            await using var lite = new SqliteConnection("Data Source=" + SqlitePath + ";Pooling=False");
            await lite.OpenAsync();
            await using var command = lite.CreateCommand();
            command.CommandText = sql;
            return (await command.ExecuteScalarAsync())?.ToString();
        }
        await using var pg = new NpgsqlConnection(PostgresConnection);
        await pg.OpenAsync();
        await using var cmd = pg.CreateCommand();
        cmd.CommandText = sql;
        return (await cmd.ExecuteScalarAsync())?.ToString();
    }

    public async Task ExecuteAsync(string sql)
    {
        if (Provider == "sqlite")
        {
            await using var lite = new SqliteConnection("Data Source=" + SqlitePath + ";Pooling=False");
            await lite.OpenAsync();
            await using var command = lite.CreateCommand();
            command.CommandText = sql;
            await command.ExecuteNonQueryAsync();
            return;
        }
        await using var pg = new NpgsqlConnection(PostgresConnection);
        await pg.OpenAsync();
        await using var cmd = pg.CreateCommand();
        cmd.CommandText = sql;
        await cmd.ExecuteNonQueryAsync();
    }

    private async Task AdminAsync(string sql)
    {
        await using var admin = new NpgsqlConnection(_server);
        await admin.OpenAsync();
        await using var command = admin.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    public async ValueTask DisposeAsync()
    {
        if (Db is not null) await Db.DisposeAsync();
        if (_database is not null) await AdminAsync("DROP DATABASE IF EXISTS \"" + _database + "\" WITH (FORCE)");
        if (_directory is not null) Directory.Delete(_directory, true);
    }
}
