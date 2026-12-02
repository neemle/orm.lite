using System.Data.Common;
using Microsoft.Data.Sqlite;
using Neemle.OrmLite.Generated;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Neemle.OrmLite.Tests.Integration.Joins;
using Npgsql;

namespace Neemle.OrmLite.Tests.Integration.Exclusive;

// A fresh database of one engine for one test, with three authors, reachable through any number of contexts of its own
// (Second) so that "another OrmContext on the same database" is a real second composition over the same file or
// database. SQLite is a scratch file, PostgreSQL a database created on the server ORMLITE_TEST_POSTGRES names.
internal sealed class ExclusiveDatabase : IAsyncDisposable
{
    internal const string Variable = "ORMLITE_TEST_POSTGRES";

    private readonly string _directory = Path.Combine(Path.GetTempPath(), "it-exclusive-" + Guid.NewGuid().ToString("N"));
    private readonly List<OrmContext> _seconds = [];
    private NpgsqlDataSource? _admin;
    private string? _database;
    private string _connectionString = "";
    private string _file = "";

    private bool _defaultAdmission;

    private ExclusiveDatabase(string provider) => Provider = provider;

    internal string Provider { get; }

    internal OrmContext Context { get; private set; } = null!;

    internal OrmMaintenance Maintenance => Context.Maintenance;

    internal string ConnectionString => _connectionString;

    // defaultAdmission keeps the provider's own admission default (the Admission tests); every other test opens with the
    // larger SQLite limit of IntegrationAdmission.
    internal static async Task<ExclusiveDatabase> OpenAsync(string provider, Action<OrmLiteOptions>? configure = null,
        bool defaultAdmission = false)
    {
        Skip.If(provider == "postgres" && Environment.GetEnvironmentVariable(Variable) is null,
            "set " + Variable + " to a PostgreSQL server connection string to run the PostgreSQL exclusive tests");
        var db = new ExclusiveDatabase(provider) { _defaultAdmission = defaultAdmission };
        Directory.CreateDirectory(db._directory);
        SqliteProviderFactory.Register();
        PostgresProviderFactory.Register();
        db._file = Path.Combine(db._directory, "exclusive.db");
        db._connectionString = provider == "sqlite"
            ? new SqliteConnectionStringBuilder { DataSource = db._file, Pooling = false }.ConnectionString
            : await db.CreatePostgresAsync();
        db.Context = await db.OpenContextAsync(configure);
        await db.Context.MigrateAsync(OrmSchema.Of("it_exclusive", JoinAuthorOrm.Descriptor).Contributions());
        foreach (var (id, name) in new[] { (Guid.Parse("30000000-0000-0000-0000-000000000001"), "Aster"),
            (Guid.Parse("30000000-0000-0000-0000-000000000002"), "Birch"),
            (Guid.Parse("30000000-0000-0000-0000-000000000003"), "Cedar") })
            await JoinAuthorOrm.InsertAsync(db.Context, new JoinAuthor { Id = id, Name = name });
        return db;
    }

    private Task<OrmContext> OpenContextAsync(Action<OrmLiteOptions>? configure = null)
    {
        // SQLite opens through its file path, which puts the file in WAL mode: a commit then does not wait for an open
        // reader (a streamed read), as it would on a rollback journal.
        var options = Provider == "sqlite"
            ? new OrmLiteOptions { Provider = Provider, Pooling = false, Path = _file }
            : new OrmLiteOptions { Provider = Provider, Pooling = false, ConnectionString = _connectionString };
        configure?.Invoke(options);
        return _defaultAdmission ? OrmLite.OpenAsync(options) : IntegrationAdmission.OpenAsync(options);
    }

    // A second context composed over the same file or database.
    internal async Task<OrmContext> SecondAsync()
    {
        var second = await OpenContextAsync();
        _seconds.Add(second);
        return second;
    }

    private async Task<string> CreatePostgresAsync()
    {
        var server = Environment.GetEnvironmentVariable(Variable)!;
        _admin = NpgsqlDataSource.Create(server);
        _database = "it_exclusive_" + Guid.NewGuid().ToString("N");
        await using var create = _admin.CreateCommand("CREATE DATABASE \"" + _database + "\"");
        await create.ExecuteNonQueryAsync();
        return new NpgsqlConnectionStringBuilder(server) { Database = _database, Pooling = false }.ConnectionString;
    }

    internal async Task<long> CountAuthorsAsync(OrmContext? context = null)
    {
        await using var connection = await (context ?? Context).DataSource.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT count(*) FROM it_join_authors";
        return Convert.ToInt64(await command.ExecuteScalarAsync());
    }

    // A raw driver connection, outside the library and so outside every gate.
    internal async Task<DbConnection> RawAsync()
    {
        DbConnection connection = Provider == "sqlite"
            ? new SqliteConnection(_connectionString) : new NpgsqlConnection(_connectionString);
        await connection.OpenAsync();
        return connection;
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var second in _seconds) await second.DisposeAsync();
        await Context.DisposeAsync();
        SqliteConnection.ClearAllPools();
        NpgsqlConnection.ClearAllPools();
        try
        {
            if (_admin is not null)
            {
                await using var drop = _admin.CreateCommand("DROP DATABASE \"" + _database + "\" WITH (FORCE)");
                await drop.ExecuteNonQueryAsync();
            }
        }
        finally
        {
            if (_admin is not null) await _admin.DisposeAsync();
            if (Directory.Exists(_directory)) Directory.Delete(_directory, true);
        }
    }
}
