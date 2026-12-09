#nullable enable
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite;

// ORML-377: the bound a statement tree is held to before any recursive pass (the shape guard, the capability walk, a
// serializer) reads it. A deeper tree ends the process by stack exhaustion, and a shared child is written once per path it
// is reached by, 2^N times for And(n, n) nested N times. The walk keeps its own stack, never recurses, and stops at the
// first excess.
internal static class StatementLimits
{
    // Nodes on the longest path from the root to a leaf, the root included.
    internal const int MaxDepth = 1000;

    // Nodes as written: the root once, every other node once per path it is reached by, times what Writes says.
    internal const int MaxNodes = 1_000_000;

    // Refuses a tree over either bound with an ArgumentException for `parameter`. With readForeign false the Children() of
    // a node from outside the Runtime is not read (the typed-statement guard refuses such a node without reading it); a
    // Runtime node with a null NodeList is not read either, since its Children() throws ahead of the named refusal.
    internal static void Require(Node tree, string parameter, bool readForeign)
    {
        var pending = new Stack<(Node Node, int Depth, long Weight)>();
        pending.Push((tree, 1, 1));
        long count = 1;
        while (pending.TryPop(out var entry))
        {
            var node = entry.Node;
            if (StatementShape.Outside(node) ? !readForeign : StatementShape.LacksList(node)) continue;
            var children = node.Children();
            for (var index = 0; index < children.Count; index++)
            {
                if (children[index] is not { } child) continue;
                if (entry.Depth == MaxDepth)
                    throw new ArgumentException("the statement tree is deeper than " + MaxDepth + " levels", parameter);
                var weight = entry.Weight * Writes(node, index);
                count += weight;
                if (count > MaxNodes)
                    throw new ArgumentException(
                        "the statement tree has more than " + MaxNodes + " nodes, a node counted every time it is written",
                        parameter);
                pending.Push((child, entry.Depth + 1, weight));
            }
        }
    }

    // The most times either provider writes the child at `index` of Children(). A serializer arm that writes a child that
    // can hold a subtree more than once must be listed here, or nesting through that child is not counted.
    internal static long Writes(Node node, int index) => node switch
    {
        Comparable comparable => comparable.Order == JsonValueOrder.Text ? 1 : 2,
        JsonArrayContainsString or MovedNumberOrEpochMillis => index < 2 ? 2 : 1,
        JsonArrayContainsAny any => index < 2 ? any.Values.Count + 1L : 1,
        CustomFieldRead read => WritesOfDocument(read.Kind),
        _ => 1,
    };

    private static long WritesOfDocument(CustomFieldKind kind) => kind switch
    {
        CustomFieldKind.Instant => 4,
        CustomFieldKind.Present => 1,
        _ => 2,
    };
}
