using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Unit.Gaps.SqlAndPostgresCore;

internal sealed class RecordingScope : IScopeSource
{
    internal List<string> Seen { get; } = [];

    internal Node? Live { get; init; }

    public QueryScope Base => QueryScope.None;

    public bool Lead => false;

    public bool AsStored { get; init; }

    public IReadOnlyList<Node> Terms(TableRef table, Node? qualifier, QueryScope scope, bool folded) => [];

    public Node? LiveTerm(TableRef table, Node? qualifier)
    {
        Seen.Add("live " + table.Table);
        return Live;
    }

    public void Read(TableRef table, bool folded) => Seen.Add("read " + table.Table);

    public void Change(TableRef table, bool folded) => Seen.Add("change " + table.Table);

    internal List<(string Table, IReadOnlyList<Node> Columns)> Projected { get; } = [];

    public void Project(TableRef table, bool folded, IReadOnlyList<Node> columns) =>
        Projected.Add((table.Table, [.. columns]));
}
