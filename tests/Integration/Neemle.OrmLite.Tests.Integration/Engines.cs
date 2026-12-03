using System.Data.Common;
using Microsoft.Data.Sqlite;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Npgsql;

namespace Neemle.OrmLite.Tests.Integration;

/// <summary>
/// A fresh database of one engine, migrated with the generated baseline of Model/, and disposed (dropped or deleted)
/// afterwards. Each test class gets its own.
/// </summary>
public abstract class Engine : IAsyncLifetime
{
    public const string PostgresVariable = "ORMLITE_TEST_POSTGRES";

    private OrmContext? _db;

    private OrmLiteOptions? _options;

    public OrmContext Db => _db ?? throw new InvalidOperationException("the engine is not open");

    public abstract string Name { get; }

    protected abstract Task<OrmLiteOptions> CreateAsync();

    protected abstract Task DropAsync();

    /// <summary>A raw driver connection to the same database, for catalog reads and direct checks.</summary>
    public abstract DbConnection Raw();

    public async Task InitializeAsync()
    {
        SqliteProviderFactory.Register();
        PostgresProviderFactory.Register();
        var options = await CreateAsync();
        if (options.Provider is null) return;
        _options = options;
        _db = await IntegrationAdmission.OpenAsync(options);
        await _db.MigrateAsync();
        await AfterMigrateAsync();
    }

    /// <summary>
    /// Runs once the database is open and migrated with every migration registered in the process (a fixture loaded by any
    /// test registers its own): a seam for a test class that needs the database in a given state.
    /// </summary>
    protected virtual Task AfterMigrateAsync() => Task.CompletedTask;

    /// <summary>A second, independent context on the same database (its own subscribers).</summary>
    public Task<OrmContext> OpenAsync() => IntegrationAdmission.OpenAsync(_options!);

    public async Task<string?> TextAsync(string sql)
    {
        await using var conn = Raw();
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        return (await cmd.ExecuteScalarAsync())?.ToString();
    }

    public async Task DisposeAsync()
    {
        if (_db is not null) await _db.DisposeAsync();
        await DropAsync();
    }

    public async Task<long> ScalarAsync(string sql)
    {
        await using var conn = Raw();
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        return Convert.ToInt64(await cmd.ExecuteScalarAsync());
    }
}

public sealed class SqliteEngine : Engine
{
    private readonly string _folder = Directory.CreateTempSubdirectory("ormlite-it-").FullName;

    private string File => Path.Combine(_folder, "it.db");

    public override string Name => "sqlite";

    protected override Task<OrmLiteOptions> CreateAsync() =>
        Task.FromResult(new OrmLiteOptions { Provider = "sqlite", Path = File });

    protected override Task DropAsync()
    {
        SqliteConnection.ClearAllPools();
        Directory.Delete(_folder, recursive: true);
        return Task.CompletedTask;
    }

    public override DbConnection Raw() => new SqliteConnection("Data Source=" + File + ";Pooling=False");
}

public class PostgresEngine : Engine
{
    private readonly string _name = "ormlite_it_" + Guid.NewGuid().ToString("N");

    private static string? Server => Environment.GetEnvironmentVariable(PostgresVariable) is { Length: > 0 } s ? s : null;

    public static bool Available => Server is not null;

    public override string Name => "postgres";

    private string Database => new NpgsqlConnectionStringBuilder(Server) { Database = _name, Pooling = false }.ConnectionString;

    protected override async Task<OrmLiteOptions> CreateAsync()
    {
        if (Server is null) return new OrmLiteOptions();
        await AdminAsync("CREATE DATABASE \"" + _name + "\"");
        return new OrmLiteOptions { Provider = "postgres", ConnectionString = Database };
    }

    protected override async Task DropAsync()
    {
        if (Server is null) return;
        NpgsqlConnection.ClearAllPools();
        await AdminAsync("DROP DATABASE IF EXISTS \"" + _name + "\" WITH (FORCE)");
    }

    public override DbConnection Raw() => new NpgsqlConnection(Database);

    private static async Task AdminAsync(string sql)
    {
        await using var admin = new NpgsqlConnection(Server);
        await admin.OpenAsync();
        await using var cmd = new NpgsqlCommand(sql, admin);
        await cmd.ExecuteNonQueryAsync();
    }
}
