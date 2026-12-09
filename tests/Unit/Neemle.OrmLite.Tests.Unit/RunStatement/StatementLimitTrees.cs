using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Unit.RunStatement;

// The trees of the ORML-377 tests. Depth is measured here by the test's own loop, never by the library's limit walk, so a
// row that says "at the limit" is checked against an instrument that is not the code under test. No tree built here is
// ever handed to theory data, an equality assert or ToString: the record members recurse.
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

    // `bottom` wrapped `levels` times.
    internal static Node Wrapped(Node bottom, int levels, Func<Node, Node> wrap)
    {
        for (var i = 0; i < levels; i++) bottom = wrap(bottom);
        return bottom;
    }

    // `bottom` under Not nodes until the term itself is `depth` deep.
    internal static Node Term(int depth, Node bottom) => Wrapped(bottom, depth - Depth(bottom), n => new Not(n));

    // A data root of exactly `depth`: Delete, Where, then the term (depth - 2 levels of it).
    internal static Delete DeleteOf(Node term) => new(new TableRef("t"), new Where([term]));

    internal static Delete DeleteDeep(int depth) => DeleteOf(Term(depth - 2, new BoolLit(true)));

    // A schema root of exactly `depth` that both providers serialize: CreateTable, CheckDef, then the predicate.
    internal static CreateTable TableOf(Node predicate) => new(
        "t", [new ColumnDef("id", new TypeRef(ColumnType.Int32))], [new CheckDef("ck_t", predicate)]);

    internal static CreateTable TableDeep(int depth) => TableOf(Term(depth - 2, new BoolLit(true)));

    // A left-leaning And chain of `depth` levels: And(And(And(true, true), true), true).
    internal static Node AndChain(int depth) =>
        Wrapped(new BoolLit(true), depth - 1, n => new And(n, new BoolLit(true)));

    // And(n, n) nested `levels` times: levels + 2 distinct nodes with the delete around them, 2^levels paths.
    internal static Node Shared(int levels) => Wrapped(new BoolLit(true), levels, n => new And(n, n));
}
