using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Unit.RunStatement;

internal static class StatementLimitTrees
{
    internal const int MaxDepth = 1000;
    internal const int MaxNodes = 1_000_000;

    internal static int Depth(Node tree)
    {
        var deepest = 0;
        var stack = new Stack<(Node Node, int Depth)>();
        stack.Push((tree, 1));
        while (stack.TryPop(out var entry))
        {
            if (entry.Depth > deepest) deepest = entry.Depth;
            foreach (var child in entry.Node.Children()) stack.Push((child, entry.Depth + 1));
        }
        return deepest;
    }

    internal static Node Wrapped(Node bottom, int levels, Func<Node, Node> wrap)
    {
        for (var i = 0; i < levels; i++) bottom = wrap(bottom);
        return bottom;
    }

    internal static Node Term(int depth, Node bottom) => Wrapped(bottom, depth - Depth(bottom), n => new Not(n));

    internal static Delete DeleteOf(Node term) => new(new TableRef("t"), new Where([term]));

    internal static Delete DeleteDeep(int depth) => DeleteOf(Term(depth - 2, new BoolLit(true)));

    internal static CreateTable TableOf(Node predicate) => new(
        "t", [new ColumnDef("id", new TypeRef(ColumnType.Int32))], [new CheckDef("ck_t", predicate)]);

    internal static CreateTable TableDeep(int depth) => TableOf(Term(depth - 2, new BoolLit(true)));

    internal static Node AndChain(int depth) =>
        Wrapped(new BoolLit(true), depth - 1, n => new And(n, new BoolLit(true)));

    internal static Node Shared(int levels) => Wrapped(new BoolLit(true), levels, n => new And(n, n));
}
