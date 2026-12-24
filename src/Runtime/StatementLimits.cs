#nullable enable
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite;

internal static class StatementLimits
{
    internal const int MaxDepth = 1000;

    internal const int MaxNodes = 1_000_000;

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

    internal static long Writes(Node node, int index) => node switch
    {
        Comparable comparable => comparable.Order == JsonValueOrder.Text ? 1 : 2,
        JsonArrayContainsString or MovedNumberOrEpochMillis => index < 2 ? 2 : 1,
        JsonArrayContainsAny any => index < 2 ? any.Values.Count + 1L : 1,
        CustomFieldRead read => WritesOfDocument(read.Kind),
        _ => node.TimesWritten(index),
    };

    private static long WritesOfDocument(CustomFieldKind kind) => kind switch
    {
        CustomFieldKind.Instant => 4,
        CustomFieldKind.Present => 1,
        _ => 2,
    };
}
