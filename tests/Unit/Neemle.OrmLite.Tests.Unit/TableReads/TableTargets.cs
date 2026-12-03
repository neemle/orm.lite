namespace Neemle.OrmLite.Tests.Unit.TableReads;

/// <summary>The two members of OrmContext and of UnitOfWork behind one shape, so a test is written once and runs on both.</summary>
public interface ITableTarget
{
    string Name { get; }

    Task<TableReadResult> ReadTableAsync(string table, TableReadOptions? options = null, CancellationToken ct = default);

    QueryStream<TableRow> StreamTableAsync(string table, TableReadOptions? options = null, CancellationToken ct = default);
}

public sealed class ContextTarget(OrmContext context) : ITableTarget
{
    public string Name => "context";

    public Task<TableReadResult> ReadTableAsync(string table, TableReadOptions? options = null, CancellationToken ct = default) =>
        context.ReadTableAsync(table, options, ct);

    public QueryStream<TableRow> StreamTableAsync(string table, TableReadOptions? options = null, CancellationToken ct = default) =>
        context.StreamTableAsync(table, options, ct);
}

public sealed class UnitTarget(UnitOfWork unit) : ITableTarget
{
    public string Name => "unit";

    public Task<TableReadResult> ReadTableAsync(string table, TableReadOptions? options = null, CancellationToken ct = default) =>
        unit.ReadTableAsync(table, options, ct);

    public QueryStream<TableRow> StreamTableAsync(string table, TableReadOptions? options = null, CancellationToken ct = default) =>
        unit.StreamTableAsync(table, options, ct);
}

/// <summary>An open database double of one provider with a target of one place (a context or a unit), disposed with the test.</summary>
public sealed class OpenTable : IAsyncDisposable
{
    private readonly OrmContext _context;

    private OpenTable(TableDatabase store, ISqlProvider provider, OrmContext context, UnitOfWork? unit, ITableTarget target)
    {
        Store = store;
        Provider = provider;
        _context = context;
        Unit = unit;
        Target = target;
    }

    public TableDatabase Store { get; }

    public ISqlProvider Provider { get; }

    public OrmContext Context => _context;

    public UnitOfWork? Unit { get; }

    public ITableTarget Target { get; }

    public static async Task<OpenTable> OpenAsync(string engine, string where, Func<string, System.Data.DataTable?>? route = null)
    {
        var provider = TableScripts.Provider(engine);
        var store = new TableDatabase();
        if (route is not null) store.Route = route;
        var context = store.Context(provider);
        if (where == "context") return new OpenTable(store, provider, context, null, new ContextTarget(context));
        var unit = await UnitOfWork.BeginAsync(context);
        return new OpenTable(store, provider, context, unit, new UnitTarget(unit));
    }

    public async ValueTask DisposeAsync()
    {
        if (Unit is not null) await Unit.DisposeAsync();
        await _context.DisposeAsync();
    }
}
