using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite;

internal interface IScopeSource
{
    IReadOnlyList<Node> Terms(string table, Node? qualifier);

    Node? LiveTerm(string table, Node? qualifier);
}

internal interface IScopedSerializer : ISerializer
{
    SerializedStatement Serialize(Node root, IScopeSource scope);
}

internal sealed record TableScope(string? SoftColumn, bool Versioned);

internal sealed class TableScopes(QueryScope scope) : IScopeSource
{
    internal static readonly string CurrentColumn = "_cur";

    internal static IScopeSource Of(QueryScope scope) => new TableScopes(scope);

    public Node? LiveTerm(string table, Node? qualifier) =>
        OrmMeta.ScopeOf(table)?.SoftColumn is { } soft ? new IsNull(new ColumnRef(soft, qualifier)) : null;

    public IReadOnlyList<Node> Terms(string table, Node? qualifier)
    {
        if (OrmMeta.ScopeOf(table) is not { } facts) return [];
        var terms = new List<Node>(2);
        if ((scope & QueryScope.IncludeDeleted) == 0 && LiveTerm(table, qualifier) is { } live) terms.Add(live);
        if (facts.Versioned && (scope & QueryScope.IncludeVersions) == 0)
            terms.Add(new Compare(CompareOp.Equal, new ColumnRef(CurrentColumn, qualifier), new IntLit(1)));
        return terms;
    }
}
