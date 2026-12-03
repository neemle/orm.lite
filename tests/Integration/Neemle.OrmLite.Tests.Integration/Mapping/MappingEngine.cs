using Microsoft.Data.Sqlite;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Npgsql;

namespace Neemle.OrmLite.Tests.Integration.Mapping;

// One fresh database on a real engine: a SQLite file in its own temp folder, or a new database on the PostgreSQL server
// that ORMLITE_TEST_POSTGRES names (tests/compose.yaml). Disposing removes it.
internal sealed class MappingEngine : IAsyncDisposable
{
    private const string Variable = "ORMLITE_TEST_POSTGRES";

    private readonly Func<Task> _drop;

    private MappingEngine(OrmContext db, Func<Task> drop)
    {
        Db = db;
        _drop = drop;
    }

    internal OrmContext Db { get; }

    internal static Task<MappingEngine> OpenAsync(string provider) =>
        provider == "sqlite" ? SqliteAsync() : PostgresAsync();

    public async ValueTask DisposeAsync()
    {
        await Db.DisposeAsync();
        await _drop();
    }

    private static async Task<MappingEngine> SqliteAsync()
    {
        SqliteProviderFactory.Register();
        var folder = Directory.CreateTempSubdirectory("ormlite-m2-").FullName;
        var db = await IntegrationAdmission.OpenAsync(new OrmLiteOptions { Provider = "sqlite", Path = Path.Combine(folder, "m2.db") });
        return new MappingEngine(db, () =>
        {
            SqliteConnection.ClearAllPools();
            Directory.Delete(folder, true);
            return Task.CompletedTask;
        });
    }

    private static async Task<MappingEngine> PostgresAsync()
    {
        var server = Environment.GetEnvironmentVariable(Variable);
        if (string.IsNullOrEmpty(server))
            throw new InvalidOperationException(Variable + " is not set; start tests/compose.yaml and name its server.");
        PostgresProviderFactory.Register();
        var name = "ormlite_m2_" + Guid.NewGuid().ToString("N");
        await using (var admin = NpgsqlDataSource.Create(server))
            await admin.CreateCommand("CREATE DATABASE \"" + name + "\"").ExecuteNonQueryAsync();
        var db = await IntegrationAdmission.OpenAsync(new OrmLiteOptions
        {
            Provider = "postgres",
            ConnectionString = new NpgsqlConnectionStringBuilder(server) { Database = name }.ConnectionString,
        });
        return new MappingEngine(db, async () =>
        {
            NpgsqlConnection.ClearAllPools();
            await using var admin = NpgsqlDataSource.Create(server);
            await admin.CreateCommand("DROP DATABASE \"" + name + "\" WITH (FORCE)").ExecuteNonQueryAsync();
        });
    }
}
