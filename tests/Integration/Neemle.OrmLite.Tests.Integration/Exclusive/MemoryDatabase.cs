using System.Data.Common;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Integration.Exclusive;

// A context on a shared in-memory SQLite database of its own, composed through OrmLite.OpenAsync (so it sits behind the
// library's gated data source and the SQLite provider's writer gate), with one raw connection held open so the database
// outlives the leases. The writer pass is a property of the real SQLite provider, so these tests need no server.
internal sealed class MemoryDatabase : IAsyncDisposable
{
    private readonly DbDataSource _plain;
    private readonly DbConnection _keeper;

    private MemoryDatabase(OrmContext context, DbDataSource plain, DbConnection keeper, string name)
    {
        Context = context;
        _plain = plain;
        _keeper = keeper;
        Name = name;
    }

    internal string Name { get; }

    internal OrmContext Context { get; }

    internal DbDataSource DataSource => Context.DataSource;

    internal ISqlProvider Provider => Context.Provider;

    internal OrmMaintenance Maintenance => Context.Maintenance;

    internal static async Task<MemoryDatabase> OpenAsync(string? name = null, Action<OrmLiteOptions>? configure = null)
    {
        SqliteProviderFactory.Register();
        name ??= "writer-pass-" + Guid.NewGuid().ToString("N");
        var connectionString = "Data Source=" + name + ";Mode=Memory;Cache=Shared";
        var plain = PlainSource(name);
        var keeper = plain.CreateConnection();
        await keeper.OpenAsync();
        var options = new OrmLiteOptions { Provider = "sqlite", ConnectionString = connectionString };
        configure?.Invoke(options);
        var context = await OrmLite.OpenAsync(options);
        return new MemoryDatabase(context, plain, keeper, name);
    }

    // A data source over the same database that is not the library's gated one: no gate and no pass (the unit tier names no
    // driver type, so it comes from the provider's factory).
    internal static DbDataSource PlainSource(string name) => SqliteProviderFactory.Instance.CreateDataSource(
        new OrmLiteOptions { Provider = "sqlite", ConnectionString = "Data Source=" + name + ";Mode=Memory;Cache=Shared" },
        DbLaneKind.Ops);

    internal async Task ExecAsync(string sql)
    {
        await using var command = _keeper.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    // A context on a private in-memory database: no database key, so no writer gate and a gate of its own.
    internal static async Task<OrmContext> OpenPrivateAsync()
    {
        SqliteProviderFactory.Register();
        return await OrmLite.OpenAsync(new OrmLiteOptions { Provider = "sqlite", ConnectionString = "Data Source=:memory:" });
    }

    // A second context over the same database, composed on its own.
    internal Task<OrmContext> SecondAsync() => OrmLite.OpenAsync(new OrmLiteOptions
    {
        Provider = "sqlite", ConnectionString = "Data Source=" + Name + ";Mode=Memory;Cache=Shared",
    });

    internal Task<ExclusiveScope> AcquireAsync(double seconds = 20) =>
        Maintenance.AcquireExclusiveAsync(new ExclusiveRequest { Timeout = TimeSpan.FromSeconds(seconds) });

    // A flow that does not inherit the caller's writer pass: the work of another request, unit of work or worker.
    internal static Task Flow(Func<Task> body)
    {
        using var _ = ExecutionContext.SuppressFlow();
        return Task.Run(body);
    }

    internal static Task<T> Flow<T>(Func<Task<T>> body)
    {
        using var _ = ExecutionContext.SuppressFlow();
        return Task.Run(body);
    }

    public async ValueTask DisposeAsync()
    {
        await Context.DisposeAsync();
        await _keeper.DisposeAsync();
        await _plain.DisposeAsync();
    }
}
