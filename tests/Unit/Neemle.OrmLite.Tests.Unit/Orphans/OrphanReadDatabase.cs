using System.Data;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Tests.Unit.Doubles;

namespace Neemle.OrmLite.Tests.Unit.Orphans;

internal sealed class OrphanReadDatabase : IAsyncDisposable, IOrmDiagnosticsSink
{
    internal OrmContext Context { get; private set; } = null!;
    internal List<StatementEvent> Statements { get; } = [];
    internal static readonly Guid Root = new(1, 0, 0, new byte[8]);
    internal static readonly Guid Child = new(2, 0, 0, new byte[8]);

    internal static Task<OrphanReadDatabase> Open()
    {
        var result = new OrphanReadDatabase();
        var options = new OrmLiteOptions();
        options.Diagnostics.Sink = result;
        options.Diagnostics.StatementLevel = OrmLogLevel.Debug;
        var provider = PostgresProvider.Instance;
        var source = new StatementDatabase { Route = Answer }.Source();
        var diagnostics = OrmDiagnostics.Create(provider, options.Diagnostics);
        result.Context = new OrmContext(new GatedDataSource(provider, source, source, source, diagnostics), provider);
        return Task.FromResult(result);
    }

    private static DataTable Answer(StatementSeen seen)
    {
        var table = new DataTable();
        table.Columns.Add("id", typeof(Guid));
        table.Columns.Add("parent_id", typeof(Guid));
        table.Columns.Add("name", typeof(string));
        var keys = seen.Values.Values.SelectMany(Keys).ToHashSet();
        var at = seen.Text.IndexOf("WHERE", StringComparison.OrdinalIgnoreCase);
        var filter = at < 0 ? "" : seen.Text[at..];
        var linked = seen.Text.Contains("u1_links", StringComparison.Ordinal);
        var byOwner = !linked && filter.Contains("parent_id", StringComparison.Ordinal);
        var masked = seen.Text.Contains("NULL AS \"name\"", StringComparison.OrdinalIgnoreCase);
        if (!linked && !byOwner && keys.Contains(Root))
            table.Rows.Add(Root, DBNull.Value, masked ? DBNull.Value : "root");
        if (keys.Contains(linked || byOwner ? Root : Child))
            table.Rows.Add(Child, Root, masked ? DBNull.Value : "child");
        return table;
    }

    private static IEnumerable<Guid> Keys(object? value) => value switch
    {
        Guid key => [key],
        IEnumerable<Guid> keys => keys,
        _ => [],
    };

    public void OnStatement(StatementEvent statement) => Statements.Add(statement);
    public void OnTransaction(TransactionEvent transaction) { }
    public ValueTask DisposeAsync() => Context.DisposeAsync();
}
