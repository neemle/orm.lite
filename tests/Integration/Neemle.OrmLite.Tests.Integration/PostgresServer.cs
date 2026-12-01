using Npgsql;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration;

// The PostgreSQL of tests/compose.yaml, named by ORMLITE_TEST_POSTGRES. A test skips without it; the CI gate requires
// every class listed in tests/integration-witness.txt to have run and passed. Each test gets fresh databases.
internal sealed class PostgresServer : IAsyncDisposable
{
    public const string Variable = "ORMLITE_TEST_POSTGRES";

    private readonly List<string> _databases = [];

    private PostgresServer(string server) => Server = server;

    public string Server { get; }

    public static PostgresServer Require()
    {
        var server = Environment.GetEnvironmentVariable(Variable);
        Skip.If(string.IsNullOrWhiteSpace(server), "set " + Variable + " to a PostgreSQL server that may create databases");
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
