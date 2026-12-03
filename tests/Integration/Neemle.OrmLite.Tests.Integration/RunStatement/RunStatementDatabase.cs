using System.Collections.Concurrent;
using System.Data.Common;
using Microsoft.Data.Sqlite;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Npgsql;

namespace Neemle.OrmLite.Tests.Integration.RunStatement;

/// <summary>The row of the ORML-290 tests: a table made by hand on either engine, with a unique code.</summary>
public sealed record RunItem(long Id, string Name, int Rank, string? Code)
{
    public const string Table = "rs_items";

    public const string Create = "CREATE TABLE rs_items (id bigint PRIMARY KEY, name text NOT NULL, rank integer NOT NULL, "
        + "code text, CONSTRAINT uq_rs_items_code UNIQUE (code))";

    public static void Register() => OrmMeta.Register<RunItem>(Table, Column, ["id", "name", "rank", "code"]);

    public static RunItem Map(DbDataReader reader) => new(
        reader.GetInt64(0), reader.GetString(1), reader.GetInt32(2), reader.IsDBNull(3) ? null : reader.GetString(3));

    private static string Column(string member) => member switch
    {
        nameof(Id) => "id",
        nameof(Name) => "name",
        nameof(Rank) => "rank",
        nameof(Code) => "code",
        _ => throw new ArgumentOutOfRangeException(nameof(member), member, "unknown member"),
    };

    public static Query<RunItem> Query(OrmContext context)
    {
        Register();
        return new Query<RunItem>(context, Map);
    }
}

/// <summary>Records every statement event of one context.</summary>
internal sealed class RunSink : IOrmDiagnosticsSink
{
    private readonly ConcurrentQueue<StatementEvent> _statements = new();

    public IReadOnlyList<StatementEvent> Statements => [.. _statements];

    public void OnStatement(StatementEvent statement) => _statements.Enqueue(statement);

    public void OnTransaction(TransactionEvent transaction)
    {
    }
}

/// <summary>
/// One fresh database of the engine a test names, with the table rs_items, a context over it that reports every
/// statement to a sink, and a raw driver connection for what the test checks. A PostgreSQL test skips without a server.
/// </summary>
internal sealed class RunDatabase : IAsyncDisposable
{
    private readonly SqliteFiles? _files;
    private readonly PostgresServer? _server;
    private readonly string _raw;

    private RunDatabase(string engine, OrmContext db, RunSink sink, string raw, SqliteFiles? files, PostgresServer? server, string? replica)
    {
        Engine = engine;
        Db = db;
        Sink = sink;
        _raw = raw;
        _files = files;
        _server = server;
        Replica = replica;
    }

    public string Engine { get; }

    public OrmContext Db { get; }

    public RunSink Sink { get; }

    public string? Replica { get; }

    public ISqlProvider Provider => Db.Provider;

    public ISqlProvider OtherProvider => Engine == "sqlite" ? PostgresProvider.Instance : SqliteProvider.Instance;

    public static async Task<RunDatabase> OpenAsync(string engine, bool replica = false, Action<OrmLiteOptions>? configure = null)
    {
        SqliteProviderFactory.Register();
        PostgresProviderFactory.Register();
        var sink = new RunSink();
        if (engine == "sqlite")
        {
            var files = new SqliteFiles();
            var path = files.Path("run.db");
            var raw = "Data Source=" + path + ";Pooling=False";
            var options = new OrmLiteOptions { Provider = "sqlite", Path = path };
            Observe(options, sink, configure);
            var db = await IntegrationAdmission.OpenAsync(options);
            await using (var connection = new SqliteConnection(raw))
            {
                await connection.OpenAsync();
                await SqliteFiles.ExecAsync(connection, RunItem.Create);
            }
            return new RunDatabase(engine, db, sink, raw, files, null, null);
        }
        var server = PostgresServer.Require();
        var database = await server.CreateDatabaseAsync();
        await PostgresServer.ExecAsync(database, RunItem.Create);
        string? replicaDatabase = null;
        if (replica)
        {
            replicaDatabase = await server.CreateDatabaseAsync();
            await PostgresServer.ExecAsync(replicaDatabase, RunItem.Create);
        }
        var pg = new OrmLiteOptions { Provider = "postgres", ConnectionString = database, ReplicaConnectionString = replicaDatabase, Pooling = false };
        Observe(pg, sink, configure);
        return new RunDatabase(engine, await IntegrationAdmission.OpenAsync(pg), sink, database, null, server, replicaDatabase);
    }

    private static void Observe(OrmLiteOptions options, RunSink sink, Action<OrmLiteOptions>? configure)
    {
        options.Diagnostics.Sink = sink;
        options.Diagnostics.StatementLevel = OrmLogLevel.Information;
        options.Diagnostics.LogParameters = true;
        configure?.Invoke(options);
    }

    public DbConnection Raw() => Engine == "sqlite" ? new SqliteConnection(_raw) : new NpgsqlConnection(_raw);

    public async Task<long> CountAsync(string where = "1 = 1", string? database = null)
    {
        await using DbConnection connection = database is null ? Raw() : new NpgsqlConnection(database);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT count(*) FROM rs_items WHERE " + where;
        return Convert.ToInt64(await command.ExecuteScalarAsync());
    }

    public async Task SeedAsync(params (long Id, string Name, int Rank, string? Code)[] rows)
    {
        await using var connection = Raw();
        await connection.OpenAsync();
        foreach (var (id, name, rank, code) in rows)
        {
            await using var command = connection.CreateCommand();
            command.CommandText = "INSERT INTO rs_items (id, name, rank, code) VALUES (" + id + ", '" + name + "', " + rank + ", "
                + (code is null ? "NULL" : "'" + code + "'") + ")";
            await command.ExecuteNonQueryAsync();
        }
    }

    public async ValueTask DisposeAsync()
    {
        await Db.DisposeAsync();
        NpgsqlConnection.ClearAllPools();
        _files?.Dispose();
        if (_server is not null) await _server.DisposeAsync();
    }
}

internal static class RunTrees
{
    private static NodeList Named(string name) =>
        [new Compare(CompareOp.Equal, new ColumnRef("name"), new Param(0, name))];

    public static Node Delete(string name) => new Delete(new TableRef(RunItem.Table), new Where(Named(name)));

    public static Node DeleteReturning(string name) => new Delete(
        new TableRef(RunItem.Table), new Where(Named(name)), new Returning([new ColumnRef("id"), new ColumnRef("name")]));

    public static Node Update(string name, int rank) => new Update(
        new TableRef(RunItem.Table), [new Assignment(new ColumnRef("rank"), new Param(1, rank))], new Where(Named(name)));

    public static Node Select(string name) => new Select(
        [new ColumnRef("id"), new ColumnRef("name"), new ColumnRef("rank"), new ColumnRef("code")],
        new TableRef(RunItem.Table), new Where(Named(name)), new OrderBy([new OrderTerm(new ColumnRef("id"), false)]));

    public static Node Count(string name) => new Select(
        [new Call(Fn.Count, [new Star()])], new TableRef(RunItem.Table), new Where(Named(name)));

    public static Node Insert(long id, string name, string? code) => new Insert(
        new TableRef(RunItem.Table),
        [new ColumnRef("id"), new ColumnRef("name"), new ColumnRef("rank"), new ColumnRef("code")],
        [new ValuesRow([new Param(0, id), new Param(1, name), new Param(2, 1), new Param(3, code)])]);

    public static Node InsertReturning(long id, string name) => new Insert(
        new TableRef(RunItem.Table),
        [new ColumnRef("id"), new ColumnRef("name"), new ColumnRef("rank")],
        [new ValuesRow([new Param(0, id), new Param(1, name), new Param(2, 1)])],
        Returning: new Returning([new ColumnRef("id")]));
}
