using Npgsql;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration;

// The PostgreSQL of tests/compose.yaml, named by ORMLITE_TEST_POSTGRES. A test skips without it; the CI gate requires
// every class listed in tests/integration-witness.txt to have run and passed. Each test gets fresh databases.
// The second server of the file, the official postgres image with the contrib extensions, is named by
// ORMLITE_TEST_POSTGRES_EXT and read the same way (ORML-440).
internal sealed class PostgresServer : IAsyncDisposable
{
    public const string Variable = "ORMLITE_TEST_POSTGRES";
    public const string ExtensionVariable = "ORMLITE_TEST_POSTGRES_EXT";

    private readonly List<string> _databases = [];

    private PostgresServer(string server) => Server = server;

    public string Server { get; }

    public static PostgresServer Require() =>
        Named(Variable, "a PostgreSQL server that may create databases");

    // The server that has the contrib extensions (pg_trgm): the postgres-ext service of tests/compose.yaml.
    public static PostgresServer RequireWithContrib() =>
        Named(ExtensionVariable, "the postgres-ext service of tests/compose.yaml (the official postgres image)");

    private static PostgresServer Named(string variable, string what)
    {
        var server = Environment.GetEnvironmentVariable(variable);
        Skip.If(string.IsNullOrWhiteSpace(server), "set " + variable + " to " + what);
        return new PostgresServer(server!);
    }

    // A new empty database; returns its connection string (no pooling, so dropping it is never held up).
    public async Task<string> CreateDatabaseAsync()
    {
        var name = "ormlite_it_" + Guid.NewGuid().ToString("N");
        await ExecAsync(Server, "CREATE DATABASE " + name);
        _databases.Add(name);
        return new NpgsqlConnectionStringBuilder(Server) { Database = name, Pooling = false }.ConnectionString;
    }

    public static async Task ExecAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var name in _databases) await ExecAsync(Server, "DROP DATABASE IF EXISTS " + name + " WITH (FORCE)");
    }
}
