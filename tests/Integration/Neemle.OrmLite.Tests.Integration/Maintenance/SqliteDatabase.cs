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

// A SQLite database for one test, opened through OrmLite.OpenAsync with a recording sink.
internal sealed class SqliteDatabase : IAsyncDisposable
{
    private readonly SqliteConnection? _keeper;

    private SqliteDatabase(string directory, string path, string raw, MaintenanceSink sink, OrmContext context,
        SqliteConnection? keeper)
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
        var context = await OrmLite.OpenAsync(Options(sink, o => { o.Path = path; o.BusyTimeoutSeconds =
            busyTimeoutSeconds; }));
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
        var context = await OrmLite.OpenAsync(Options(sink, o => { o.Path = path; o.BusyTimeoutSeconds =
            busyTimeoutSeconds; }));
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
        var directory = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "ormlite-maint-" + Guid.NewGuid()
            .ToString("N"));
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
