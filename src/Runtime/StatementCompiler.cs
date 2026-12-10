using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite;

public static class StatementCompiler
{
    public static Statement Compile(Node tree, ISqlProvider provider, StatementKind kind, string? table = null,
        QueryScope scope = QueryScope.None)
    {
        if (kind == StatementKind.Write && tree is not null) VersionedGuard.Refuse(tree, VersionedGuard.ByHand);
        return Compile(tree!, provider, kind, table, scope, false);
    }

    internal static Statement Compile(Node tree, ISqlProvider provider, StatementKind kind, string? table,
        QueryScope scope, bool lead)
    {
        if (tree is null) throw new ArgumentNullException(nameof(tree));
        if (provider is null) throw new ArgumentNullException(nameof(provider));
        StatementLimits.Require(tree, nameof(tree), readForeign: true);
        var shape = StatementShape.Inspect(tree);
        if (shape.Unreadable) throw new ArgumentException(shape.Refusal, nameof(tree));
        NameRules.Refuse(provider, kind, shape);
        return Statement.Compiled(tree, provider, kind, table, shape, scope, lead);
    }

    public static IReadOnlyList<Capability> RequiredBy(Node tree)
    {
        StatementLimits.Require(tree, nameof(tree), readForeign: true);
        var found = new List<Capability>();
        Walk(tree, node =>
        {
            foreach (var capability in node.Requires())
                if (!found.Contains(capability)) found.Add(capability);
        });
        return found;
    }

    internal static void RequireCapabilities(Node tree, ISqlProvider provider, string? table)
    {
        Walk(tree, node =>
        {
            foreach (var capability in node.Requires())
                if (provider.Capabilities.Of(capability) == Support.None)
                    throw new CapabilityNotSupportedException(provider.Id, node.Name, capability, table);
        });
    }

    private static void Walk(Node node, Action<Node> visit)
    {
        visit(node);
        foreach (var child in node.Children()) Walk(child, visit);
    }

    // The parameters of a compiled statement are a read-only copy of what the serializer wrote: nobody holds the list behind
    // them, so a caller cannot cast it and add, remove or replace a parameter after the statement was stamped. The copy is
    // shallow: a value that is itself mutable (an array or a list) stays mutable through the caller's own reference to it.
    internal static IReadOnlyList<StatementParameter> Ordered(IReadOnlyList<StatementParameter> written)
    {
        var byName = new Dictionary<string, StatementParameter>(StringComparer.Ordinal);
        var kept = new List<StatementParameter>(written.Count);
        foreach (var parameter in written)
        {
            if (byName.TryGetValue(parameter.Name, out var seen))
            {
                if (!ParamValues.AreEqual(seen.Value, parameter.Value))
                    throw new InvalidOperationException(
                        $"parameter {parameter.Name} is written with two different values.");
                continue;
            }
            byName.Add(parameter.Name, parameter);
            kept.Add(parameter);
        }
        return Array.AsReadOnly(kept.OrderBy(p => p.Ordinal).ToArray());
    }
}
