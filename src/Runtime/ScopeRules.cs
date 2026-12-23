using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite;

internal interface IScopeSource
{
    QueryScope Base { get; }

    bool Lead { get; }

    bool AsStored { get; }

    IReadOnlyList<Node> Terms(TableRef table, Node? qualifier, QueryScope scope, bool folded);

    Node? LiveTerm(TableRef table, Node? qualifier);

    void Read(TableRef table, bool folded);

    void Change(TableRef table, bool folded);
}

internal interface IScopedSerializer : ISerializer
{
    SerializedStatement Serialize(Node root, IScopeSource scope);
}

internal enum ScopeMode
{
    Run,
    View,
    Migration,
}

internal sealed record VersionAccess(string Operation, string? Writes = null);

internal sealed record VersionedUse(string Table, bool Changes);

internal sealed class TableScopes(QueryScope scope, bool lead, ScopeMode mode, VersionAccess access) : IScopeSource
{
    internal static readonly string CurrentColumn = "_cur";

    private readonly List<VersionedUse> _uses = [];

    internal IReadOnlyList<VersionedUse> Uses => _uses;

    public QueryScope Base => scope;

    public bool Lead => lead;

    public bool AsStored => mode == ScopeMode.Migration;

    private static (string Table, TableFacts Facts)? Versioned(TableRef table, bool folded)
    {
        if (OrmMeta.VersionedOf(table.Table, folded) is { } held)
            return (held.Table, table.Facts is { Versioned: true } own ? own : held.Scope);
        return table.Facts is { Versioned: true } facts ? (table.Table, facts) : null;
    }

    private static TableFacts? FactsOf(TableRef table, bool folded) =>
        Versioned(table, folded)?.Facts ?? table.Facts ?? OrmMeta.ScopeOf(table.Table);

    public Node? LiveTerm(TableRef table, Node? qualifier) =>
        !AsStored && FactsOf(table, false)?.SoftColumn is { } soft ? new IsNull(new ColumnRef(soft, qualifier)) : null;

    public IReadOnlyList<Node> Terms(TableRef table, Node? qualifier, QueryScope scope, bool folded)
    {
        if (AsStored || FactsOf(table, folded) is not { } facts) return [];
        var terms = new List<Node>(2);
        if ((scope & QueryScope.IncludeDeleted) == 0 && !table.Bare && facts.SoftColumn is { } soft)
            terms.Add(new IsNull(new ColumnRef(soft, qualifier)));
        if (facts.Versioned && (scope & QueryScope.IncludeVersions) == 0)
            terms.Add(new Compare(CompareOp.Equal, new ColumnRef(CurrentColumn, qualifier), new IntLit(1)));
        return terms;
    }

    public void Read(TableRef table, bool folded)
    {
        if (AsStored && Versioned(table, folded) is { } held) _uses.Add(new VersionedUse(held.Table, false));
    }

    public void Change(TableRef table, bool folded)
    {
        if (Versioned(table, folded) is not { } held) return;
        if (mode != ScopeMode.Run) _uses.Add(new VersionedUse(held.Table, true));
        else if (!string.Equals(access.Writes, held.Table, StringComparison.Ordinal))
            throw new RowHistoryModeException(held.Table, RowHistoryMode.Orm, RowHistoryRefusal.NotAvailable, access.Operation);
    }
}
