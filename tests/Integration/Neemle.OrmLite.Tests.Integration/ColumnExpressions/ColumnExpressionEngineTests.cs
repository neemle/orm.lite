using Microsoft.Data.Sqlite;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Npgsql;

namespace Neemle.OrmLite.Tests.Integration.ColumnExpressions;

// ORML-280 on real SQLite and real PostgreSQL: every term and predicate decides the expected rows through the typed
// statement executor, hostile text and names stay data, and a predicate placed in an index builds the same index as the
// condition it converts from. The table of each test is made by the migration runner; every test has its own database.
public sealed class ColumnExpressionEngineTests
{
    private static async Task<(OrmContext Db, IDisposable? Files)> OpenSqliteAsync()
    {
        SqliteProviderFactory.Register();
        var files = new SqliteFiles();
        var db = await OrmLite.OpenAsync(new OrmLiteOptions { Provider = "sqlite", Path = files.Path("ce.db") });
        return (db, files);
    }

    private static async Task<(OrmContext Db, PostgresServer Server)> OpenPostgresAsync()
    {
        PostgresProviderFactory.Register();
        var server = PostgresServer.Require();
        var database = await server.CreateDatabaseAsync();
        return (await OrmLite.OpenAsync(new OrmLiteOptions { Provider = "postgres", ConnectionString = database, Pooling = false }), server);
    }

    [Fact(DisplayName = "ORML-280 AC1 AC2 every term and predicate decides the expected rows on SQLite, NULL logic and hostile text included")]
    public async Task Terms_decide_rows_on_sqlite()
    {
        var (db, files) = await OpenSqliteAsync();
        using (files)
        await using (db) await new ColumnExpressionScenario(db, "sqlite").RunAsync();
    }

    [SkippableFact(DisplayName = "ORML-280 AC1 AC2 every term and predicate decides the expected rows on PostgreSQL, NULL logic and hostile text included")]
    public async Task Terms_decide_rows_on_postgres()
    {
        var (db, server) = await OpenPostgresAsync();
        await using (server)
        await using (db) await new ColumnExpressionScenario(db, "postgres").RunAsync();
        NpgsqlConnection.ClearAllPools();
    }

    [Fact(DisplayName = "ORML-280 AC4 a predicate in CreateIndex.Where builds the index the converted condition builds, and a predicate no condition can say behaves as a partial unique index on SQLite")]
    public async Task Indexes_on_sqlite()
    {
        var (db, files) = await OpenSqliteAsync();
        using (files)
        await using (db)
            await new ColumnExpressionIndexScenario(
                db,
                "sqlite",
                e => e is SqliteException { SqliteErrorCode: 19, SqliteExtendedErrorCode: 2067 },
                "SELECT sql FROM sqlite_master WHERE type = 'index' AND name = '{0}'").RunAsync();
    }

    [SkippableFact(DisplayName = "ORML-280 AC4 a predicate in CreateIndex.Where builds the index the converted condition builds, and a predicate no condition can say behaves as a partial unique index on PostgreSQL")]
    public async Task Indexes_on_postgres()
    {
        var (db, server) = await OpenPostgresAsync();
        await using (server)
        await using (db)
            await new ColumnExpressionIndexScenario(
                db,
                "postgres",
                e => e is PostgresException { SqlState: "23505" },
                "SELECT indexdef FROM pg_indexes WHERE indexname = '{0}'").RunAsync();
        NpgsqlConnection.ClearAllPools();
    }
}
