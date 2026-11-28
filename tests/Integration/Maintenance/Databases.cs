using System.Collections.Concurrent;
using System.Data.Common;
using System.Globalization;
using System.Security.Cryptography;
using Microsoft.Data.Sqlite;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Npgsql;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.Maintenance;

// Records every statement event of one context; maintenance assertions read the Maintenance ones.
internal sealed class MaintenanceSink : IOrmDiagnosticsSink
{
    private readonly ConcurrentQueue<StatementEvent> _statements = new();

    public void OnStatement(StatementEvent statement) => _statements.Enqueue(statement);

    public void OnTransaction(TransactionEvent transaction)
    {
    }

    internal IReadOnlyList<StatementEvent> Maintenance => [.. _statements.Where(s => s.Kind == StatementKind.Maintenance)];
}

// Counts the connections a maintenance call opens through a context's gated source.
internal sealed class OpenCountingDataSource(DbDataSource inner) : DbDataSource
{
    private int _opens;

    internal int Opens => Volatile.Read(ref _opens);

    public override string ConnectionString => inner.ConnectionString;

    protected override DbConnection CreateDbConnection() => throw new NotSupportedException("open asynchronously.");

    protected override async ValueTask<DbConnection> OpenDbConnectionAsync(CancellationToken cancellationToken = default)
    {
        Interlocked.Increment(ref _opens);
        return await inner.OpenConnectionAsync(cancellationToken);
    }
}

// Runs only with ORMLITE_TEST_POSTGRES set; the CI gate fails when a listed class skipped.
public sealed class PostgresFactAttribute : FactAttribute
{
    public const string Variable = "ORMLITE_TEST_POSTGRES";

    public PostgresFactAttribute()
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable(Variable)))
            Skip = "set " + Variable + " to a connection string of a PostgreSQL server that may create databases";
    }
}

internal static class Sql
{
    internal static async Task ExecAsync(DbConnection connection, string sql, DbTransaction? transaction = null)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    internal static async Task<long> LongAsync(DbConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToInt64(await command.ExecuteScalarAsync(), CultureInfo.InvariantCulture);
    }

    internal static async Task<List<string>> DumpAsync(DbConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await using var reader = await command.ExecuteReaderAsync();
        var rows = new List<string>();
        while (await reader.ReadAsync())
        {
            var cells = new string?[reader.FieldCount];
            for (var i = 0; i < cells.Length; i++)
                cells[i] = reader.IsDBNull(i) ? null : Convert.ToString(reader.GetValue(i), CultureInfo.InvariantCulture);
            rows.Add(string.Join("|", cells));
        }
        return rows;
    }

    internal static EntityDescriptor Table(string name) => EntityDescriptor.Of("Fixture" + name, name, true);

    internal static IndexDescriptor Index(string name) => new(name, false, false, [], []);
}

// A SQLite database for one test, opened through OrmLite.OpenAsync with a recording sink.
internal sealed class SqliteDatabase : IAsyncDisposable
{
    private readonly SqliteConnection? _keeper;

    private SqliteDatabase(string directory, string path, string raw, MaintenanceSink sink, OrmContext context, SqliteConnection? keeper)
    {
        Directory = directory;
        Path = path;
        Raw = raw;
        Sink = sink;
        Context = context;
        _keeper = keeper;
    }

    internal string Directory { get; }

    internal string Path { get; }

    internal string Raw { get; }

    internal MaintenanceSink Sink { get; }

    internal OrmContext Context { get; }

    internal OrmMaintenance Maintenance => Context.Maintenance;

    internal string WalPath => Path + "-wal";

    // A WAL file database. One idle connection that has read the database stays open for the test's lifetime: when the
    // last connection to a WAL database closes, SQLite checkpoints and deletes the log itself.
    internal static async Task<SqliteDatabase> WalAsync(int busyTimeoutSeconds = 2)
    {
        var directory = NewDirectory();
        var path = System.IO.Path.Combine(directory, "maint.db");
        var raw = "Data Source=" + path + ";Pooling=False";
        var sink = new MaintenanceSink();
        var context = await OrmLite.OpenAsync(Options(sink, o => { o.Path = path; o.BusyTimeoutSeconds = busyTimeoutSeconds; }));
        SqliteConnection.ClearAllPools();
        var keeper = new SqliteConnection(raw);
        await keeper.OpenAsync();
        await Sql.LongAsync(keeper, "SELECT count(*) FROM sqlite_master");
        return new SqliteDatabase(directory, path, raw, sink, context, keeper);
    }

    // A file database in rollback-journal mode, still behind the library's gated data source.
    internal static async Task<SqliteDatabase> JournalAsync(int busyTimeoutSeconds = 2)
    {
        var directory = NewDirectory();
        var path = System.IO.Path.Combine(directory, "journal.db");
        var raw = "Data Source=" + path + ";Pooling=False";
        var sink = new MaintenanceSink();
        var context = await OrmLite.OpenAsync(Options(sink, o => { o.Path = path; o.BusyTimeoutSeconds = busyTimeoutSeconds; }));
        SqliteConnection.ClearAllPools();
        await using (var back = new SqliteConnection(raw))
        {
            await back.OpenAsync();
            await Sql.ExecAsync(back, "PRAGMA journal_mode=DELETE");
        }
        return new SqliteDatabase(directory, path, raw, sink, context, null);
    }

    // A shared-cache in-memory database, kept alive by one open connection for the test's lifetime.
    internal static async Task<SqliteDatabase> MemoryAsync()
    {
        var raw = "Data Source=maint-" + Guid.NewGuid().ToString("N") + ";Mode=Memory;Cache=Shared";
        var keeper = new SqliteConnection(raw);
        await keeper.OpenAsync();
        var sink = new MaintenanceSink();
        var context = await OrmLite.OpenAsync(Options(sink, o => o.ConnectionString = raw));
        return new SqliteDatabase("", "", raw, sink, context, keeper);
    }

    private static OrmLiteOptions Options(MaintenanceSink sink, Action<OrmLiteOptions> configure)
    {
        SqliteProviderFactory.Register();
        var options = new OrmLiteOptions { Provider = "sqlite" };
        configure(options);
        options.Diagnostics.Sink = sink;
        options.Diagnostics.StatementLevel = OrmLogLevel.Information;
        return options;
    }

    internal static string NewDirectory()
    {
        var directory = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "ormlite-maint-" + Guid.NewGuid().ToString("N"));
        System.IO.Directory.CreateDirectory(directory);
        return directory;
    }

    internal async Task<SqliteConnection> RawAsync()
    {
        var connection = new SqliteConnection(Raw);
        await connection.OpenAsync();
        return connection;
    }

    internal async Task ExecAsync(string sql)
    {
        await using var connection = await RawAsync();
        await Sql.ExecAsync(connection, sql);
    }

    internal async Task<long> LongAsync(string sql)
    {
        await using var connection = await RawAsync();
        return await Sql.LongAsync(connection, sql);
    }

    internal async Task<List<string>> DumpAsync(string sql)
    {
        await using var connection = await RawAsync();
        return await Sql.DumpAsync(connection, sql);
    }

    internal string FileHash() => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path)));

    // The same gated source under another provider, counting the connections a call opens.
    internal (OrmMaintenance Maintenance, OpenCountingDataSource Source) With(ISqlProvider provider)
    {
        var source = new OpenCountingDataSource(Context.DataSource);
        return (new OrmContext(source, provider).Maintenance, source);
    }

    public async ValueTask DisposeAsync()
    {
        await Context.DisposeAsync();
        if (_keeper is not null) await _keeper.DisposeAsync();
        SqliteConnection.ClearAllPools();
        if (Directory.Length > 0 && System.IO.Directory.Exists(Directory))
        {
            try { System.IO.Directory.Delete(Directory, true); }
            catch (IOException) { }
        }
    }
}

// A throwaway PostgreSQL database for one test, opened through OrmLite.OpenAsync with a recording sink.
internal sealed class PostgresDatabase : IAsyncDisposable
{
    private readonly string _database;

    private PostgresDatabase(string database, string connectionString, MaintenanceSink sink, OrmContext context)
    {
        _database = database;
        ConnectionString = connectionString;
        Sink = sink;
        Context = context;
    }

    private static string Server => Environment.GetEnvironmentVariable(PostgresFactAttribute.Variable)
        ?? throw new InvalidOperationException("set " + PostgresFactAttribute.Variable);

    internal string ConnectionString { get; }

    internal MaintenanceSink Sink { get; }

    internal OrmContext Context { get; }

    internal OrmMaintenance Maintenance => Context.Maintenance;

    internal static async Task<PostgresDatabase> CreateAsync()
    {
        var database = "ormlite_maint_" + Guid.NewGuid().ToString("N");
        await using (var admin = new NpgsqlConnection(Server))
        {
            await admin.OpenAsync();
            await Sql.ExecAsync(admin, "CREATE DATABASE \"" + database + "\"");
        }
        PostgresProviderFactory.Register();
        var connectionString = new NpgsqlConnectionStringBuilder(Server) { Database = database }.ConnectionString;
        var sink = new MaintenanceSink();
        var options = new OrmLiteOptions { Provider = "postgres", ConnectionString = connectionString };
        options.Diagnostics.Sink = sink;
        options.Diagnostics.StatementLevel = OrmLogLevel.Information;
        return new PostgresDatabase(database, connectionString, sink, await OrmLite.OpenAsync(options));
    }

    internal async Task<NpgsqlConnection> RawAsync()
    {
        var connection = new NpgsqlConnection(ConnectionString);
        await connection.OpenAsync();
        return connection;
    }

    internal async Task ExecAsync(string sql)
    {
        await using var connection = await RawAsync();
        await Sql.ExecAsync(connection, sql);
    }

    internal async Task<long> LongAsync(string sql)
    {
        await using var connection = await RawAsync();
        return await Sql.LongAsync(connection, sql);
    }

    internal async Task<List<string>> DumpAsync(string sql)
    {
        await using var connection = await RawAsync();
        return await Sql.DumpAsync(connection, sql);
    }

    internal Task<long> RelFileNodeAsync(string relation) =>
        LongAsync("SELECT relfilenode FROM pg_class WHERE relname = '" + relation + "'");

    internal (OrmMaintenance Maintenance, OpenCountingDataSource Source) Counting()
    {
        var source = new OpenCountingDataSource(Context.DataSource);
        return (new OrmContext(source, Context.Provider).Maintenance, source);
    }

    public async ValueTask DisposeAsync()
    {
        await Context.DisposeAsync();
        NpgsqlConnection.ClearAllPools();
        await using var admin = new NpgsqlConnection(Server);
        await admin.OpenAsync();
        await Sql.ExecAsync(admin, "DROP DATABASE IF EXISTS \"" + _database + "\" WITH (FORCE)");
    }
}

// SQLite's own reading of an answer, fed by a command the test renders instead of the provider: the real engine answers
// shapes SQLite's maintenance commands never do.
internal sealed class RenderedBy(string text) : ISqlProvider, IMaintenanceProvider
{
    private static IMaintenanceProvider Inner => SqliteProvider.Instance;

    public string Id => "sqlite-rendered";

    public CapabilitySet Capabilities => SqliteProvider.Instance.Capabilities;

    public ISerializer CreateSerializer() => SqliteProvider.Instance.CreateSerializer();

    public ValueTask<IAsyncDisposable?> EnterWriteAsync(DbDataSource source, CancellationToken ct = default) =>
        SqliteProvider.Instance.EnterWriteAsync(source, ct);

    public bool CheckpointsBeforeVacuum => true;

    public string RenderCheckpoint() => text;

    public string RenderVacuum() => Inner.RenderVacuum();

    public string RenderIntegrityCheck(int maxFindings) => text;

    public ValueTask<MaintenanceStatus> ReadCheckpointAsync(DbDataReader reader, CancellationToken ct) => Inner.ReadCheckpointAsync(reader, ct);

    public ValueTask<IntegrityCheckResult> ReadIntegrityCheckAsync(DbDataReader reader, int maxFindings, CancellationToken ct) =>
        Inner.ReadIntegrityCheckAsync(reader, maxFindings, ct);
}

// A provider with the port and every capability, implementing no member of the port.
internal sealed class BareSqlite : ISqlProvider, IMaintenanceProvider
{
    public string Id => "bare";

    public CapabilitySet Capabilities => SqliteProvider.Instance.Capabilities;

    public ISerializer CreateSerializer() => SqliteProvider.Instance.CreateSerializer();
}

// A provider that knows nothing of maintenance.
internal sealed class Portless : ISqlProvider
{
    public string Id => "portless";

    public CapabilitySet Capabilities => SqliteProvider.Instance.Capabilities;

    public ISerializer CreateSerializer() => SqliteProvider.Instance.CreateSerializer();
}

internal static class Wait
{
    // Holds the writer gate of a database through an ORM unit of work in another flow until released.
    internal static async Task<(Task Run, TaskCompletionSource Release)> HoldGateAsync(OrmContext context)
    {
        var held = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var run = Task.Run(async () =>
        {
            await using var unit = await UnitOfWork.BeginAsync(context);
            held.SetResult();
            await release.Task;
            await unit.CommitAsync();
        });
        await Task.WhenAny(held.Task, run);
        Assert.True(held.Task.IsCompletedSuccessfully, "the unit of work did not take the gate");
        return (run, release);
    }
}
