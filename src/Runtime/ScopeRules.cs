using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite;

internal interface IScopeSource
{
    QueryScope Base { get; }

    bool Lead { get; }

    IReadOnlyList<Node> Terms(TableRef table, Node? qualifier, QueryScope scope);

    Node? LiveTerm(TableRef table, Node? qualifier);
}

internal interface IScopedSerializer : ISerializer
{
    SerializedStatement Serialize(Node root, IScopeSource scope);
}

internal sealed class TableScopes(QueryScope scope, bool lead) : IScopeSource
{
    internal static readonly string CurrentColumn = "_cur";

    internal static IScopeSource Of(QueryScope scope, bool lead) => new TableScopes(scope, lead);

    private static TableFacts? FactsOf(TableRef table) => table.Facts ?? OrmMeta.ScopeOf(table.Table);

    public Node? LiveTerm(TableRef table, Node? qualifier) =>
        FactsOf(table)?.SoftColumn is { } soft ? new IsNull(new ColumnRef(soft, qualifier)) : null;

    public QueryScope Base => scope;

    public bool Lead => lead;

    public IReadOnlyList<Node> Terms(TableRef table, Node? qualifier, QueryScope scope)
    {
        if (FactsOf(table) is not { } facts) return [];
        var terms = new List<Node>(2);
        if ((scope & QueryScope.IncludeDeleted) == 0 && LiveTerm(table, qualifier) is { } live) terms.Add(live);
        if (facts.Versioned && (scope & QueryScope.IncludeVersions) == 0)
            terms.Add(new Compare(CompareOp.Equal, new ColumnRef(CurrentColumn, qualifier), new IntLit(1)));
        return terms;
    }
}
