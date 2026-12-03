using Microsoft.Data.Sqlite;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Npgsql;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration;

// One real database per test class: SQLite in a scratch file, PostgreSQL as a fresh database on the server that
// ORMLITE_TEST_POSTGRES names (tests/compose.yaml). Both get the same two tables and the same rows.
public abstract class Database : IAsyncLifetime
{
    private const string Schema =
        "CREATE TABLE branches (id bigint PRIMARY KEY, parent_id bigint NULL, name text NOT NULL, rank integer NOT NULL);"
        + "CREATE TABLE leaves (id bigint PRIMARY KEY, branch_id bigint NOT NULL, label text NOT NULL);"
        + "CREATE TABLE loose (id bigint PRIMARY KEY, parent_id bigint NULL);"
        + "CREATE TABLE keyless (id bigint NOT NULL, parent_id bigint NULL);"
        + "CREATE TABLE soft_branches (id bigint PRIMARY KEY, parent_id bigint NULL, deleted_at text NULL);"
        + "INSERT INTO soft_branches (id, parent_id, deleted_at) VALUES (1, NULL, NULL), (2, 1, '2026-01-01'), (3, 2, NULL)";

    public OrmContext Context { get; private set; } = null!;

    public virtual string? Unavailable => null;

    public async Task InitializeAsync()
    {
        if (Unavailable is not null) return;
        Context = await OpenAsync();
        foreach (var statement in Schema.Split(';')) await ExecuteAsync(statement);
        await QueryModel.SeedAsync(Context);
    }

    public async Task DisposeAsync()
    {
        if (Unavailable is not null) return;
        await Context.DisposeAsync();
        await DropAsync();
    }

    public void RequireAvailable() => Skip.If(Unavailable is not null, Unavailable);

    public async Task ExecuteAsync(string sql)
    {
        await using var connection = await Context.DataSource.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    protected abstract Task<OrmContext> OpenAsync();

    protected abstract Task DropAsync();
}

public sealed class SqliteDatabase : Database
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "ormlite-it-" + Guid.NewGuid().ToString("N"));

    protected override Task<OrmContext> OpenAsync()
    {
        Directory.CreateDirectory(_directory);
        SqliteProviderFactory.Register();
        return IntegrationAdmission.OpenAsync(new OrmLiteOptions { Provider = "sqlite", Path = Path.Combine(_directory, "it.db") });
    }

    protected override Task DropAsync()
    {
        SqliteConnection.ClearAllPools();
        Directory.Delete(_directory, true);
        return Task.CompletedTask;
    }
}

public sealed class PostgresDatabase : Database
{
    public const string Variable = "ORMLITE_TEST_POSTGRES";

    private readonly string _name = "ormlite_it_" + Guid.NewGuid().ToString("N");

    private static string? Server => Environment.GetEnvironmentVariable(Variable);

    public string ConnectionString { get; private set; } = "";

    public override string? Unavailable => string.IsNullOrWhiteSpace(Server)
        ? $"set {Variable} to a PostgreSQL server (tests/compose.yaml) to run the PostgreSQL half of the Integration tier."
        : null;

    protected override async Task<OrmContext> OpenAsync()
    {
        await using (var admin = new NpgsqlConnection(Server))
        {
            await admin.OpenAsync();
            await using var create = admin.CreateCommand();
            create.CommandText = $"CREATE DATABASE \"{_name}\"";
            await create.ExecuteNonQueryAsync();
        }
        PostgresProviderFactory.Register();
        ConnectionString = new NpgsqlConnectionStringBuilder(Server) { Database = _name }.ConnectionString;
        return await IntegrationAdmission.OpenAsync(new OrmLiteOptions { Provider = "postgres", ConnectionString = ConnectionString });
    }

    protected override async Task DropAsync()
    {
        NpgsqlConnection.ClearAllPools();
        await using var admin = new NpgsqlConnection(Server);
        await admin.OpenAsync();
        await using var drop = admin.CreateCommand();
        drop.CommandText = $"DROP DATABASE IF EXISTS \"{_name}\" WITH (FORCE)";
        await drop.ExecuteNonQueryAsync();
    }
}
