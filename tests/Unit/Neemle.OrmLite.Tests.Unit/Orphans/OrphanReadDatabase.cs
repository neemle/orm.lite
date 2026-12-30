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
        var keys = seen.Values.Values.SelectMany(Keys).ToHashSet();
        var masked = seen.Text.Contains("NULL AS \"name\"", StringComparison.OrdinalIgnoreCase);
        var table = new DataTable();
        table.Columns.Add("id", typeof(Guid));
        table.Columns.Add("parent_id", typeof(Guid));
        table.Columns.Add("name", typeof(string));
        foreach (var (id, parent, name) in Scripted(seen.Text, keys))
            table.Rows.Add(id, parent, masked ? DBNull.Value : name);
        return table;
    }

    private static (Guid Id, object Parent, string Name)[] Scripted(string sql, HashSet<Guid> keys)
    {
        (Guid Id, object Parent, string Name) root = (Root, DBNull.Value, "root");
        (Guid Id, object Parent, string Name) child = (Child, Root, "child");
        var at = sql.IndexOf("WHERE", StringComparison.OrdinalIgnoreCase);
        var related = sql.Contains("u1_links", StringComparison.Ordinal)
            || (at >= 0 && sql[at..].Contains("parent_id", StringComparison.Ordinal));
        if (related) return keys.Contains(Root) ? [child] : [];
        return new[] { root, child }.Where(row => keys.Contains(row.Id)).ToArray();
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
