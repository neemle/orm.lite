using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite;

public static class DdlCompiler
{
    public static IReadOnlyList<Statement> Compile(Node op, ISqlProvider provider)
    {
        ArgumentNullException.ThrowIfNull(op);
        ArgumentNullException.ThrowIfNull(provider);
        var owned = OwnedObjects.LazyRuleFor(provider);
        Walk(op, node => Check(node, provider, owned));
        var lowered = provider.Lower(op);
        if (lowered is Script script)
            return script.Statements.Select(s => StatementCompiler.Compile(s, provider, StatementKind.Ddl)).ToList();
        return [StatementCompiler.Compile(lowered, provider, StatementKind.Ddl)];
    }

    public static void Validate(Node op, ISqlProvider provider)
    {
        ArgumentNullException.ThrowIfNull(op);
        ArgumentNullException.ThrowIfNull(provider);
        var owned = OwnedObjects.LazyRuleFor(provider);
        Walk(op, node => Check(node, provider, owned));
    }

    public static IReadOnlyList<string> Render(IEnumerable<Node> ops, ISqlProvider provider) =>
        ops.SelectMany(op => Compile(op, provider)).Select(s => s.Text).ToList();

    private static void Check(
        Node node, ISqlProvider provider, Lazy<Func<Node, (string Kind, string Name)?>?> owned)
    {
        if (node is SetComment comment) CommentRules.Check(comment);
        NameRules.Literal(node);
        NameRules.Names(node);
        DeclaredIdentifiers.Check(node, provider);
        if (StatementShape.UnquotedNameRefusal(node) is { } unquoted)
            throw new ArgumentException($"{unquoted}: a name written without quotes must be a plain name (ASCII letters, digits and underscore, not starting with a digit, not a reserved word).", nameof(node));
        if (node is UpdateData update && update.Assignments.Any(a => a is not Assignment))
            throw new ArgumentException($"UpdateData on table '{update.Table}' holds a slot of its SET list that is not an Assignment; build the list with ColumnAssignment.Set.", nameof(node));
        if (node is RawSql { ProviderId: { } scope } && !string.Equals(scope, provider.Id, StringComparison.Ordinal))
            throw new InvalidOperationException(
                $"raw SQL is scoped to provider '{scope}' and cannot run on provider '{provider.Id}'.");
        if (node is CreateIndex create && create.Refusal() is { } reason)
            throw new ArgumentException($"The index '{create.Index}' on table '{create.Table}' {reason}", nameof(node));
        if (node is ReconcileIndex { Create: { Concurrently: true } built })
            throw new ArgumentException(
                $"The index '{built.Index}' on table '{built.Table}' is reconciled inside a transaction and asks for a concurrent build; drop Concurrently, or create it with CreateIndexConcurrently in a migration of its own.",
                nameof(node));
        RequireCapabilities(node, provider);
        OwnedObjects.Check(node, provider, owned.Value);
        if (node is AlterColumn alter) AlterColumnRules.Require(alter);
        if (node is Script script && script.Statements.OfType<AlterColumn>().Any()) AlterColumnRules.RefuseInScript();
        if (node is Script nested && nested.Statements.FirstOrDefault(ConstraintGuards.NeedsCatalogue) is { } guarded) ConstraintGuards.RefuseInScript(guarded);
        if (node is CheckDef check) CheckRules.RequireDeterministic(check.Predicate, nameof(node), "CheckDef");
        if (node is CreateTable table) TableRules.RequireDistinctConstraintNames(table, nameof(node));
    }

    // The capability rule alone, so that the migration runner can hold a provider to the capabilities it states even
    // when the provider hands out a planner that validates against another provider (a decorator that forwards its
    // Planner).
    internal static void RequireCapabilities(IReadOnlyList<Node> operations, ISqlProvider provider)
    {
        foreach (var operation in operations) Walk(operation, node => RequireCapabilities(node, provider));
    }

    // The owned-name rule alone, for the same reason: a planner a provider forwards validates against the provider it
    // was made for, so a wrapper that reports another id (or forwards the serializer of another dialect) would be held
    // to that provider's names only. The runner holds the operations to the names of the provider it was handed, with
    // the id that provider reports, before the planner validates them.
    internal static void RequireNotOwned(IReadOnlyList<Node> operations, ISqlProvider provider)
    {
        var owned = OwnedObjects.LazyRuleFor(provider);
        foreach (var operation in operations) Walk(operation, node => OwnedObjects.Check(node, provider, owned.Value));
    }

    internal static void RequireCapabilities(Node node, ISqlProvider provider)
    {
        foreach (var capability in node.Requires())
            if (provider.Capabilities.Of(capability) == Support.None)
                throw (node is ReconcileIndex reconcile ? reconcile.Create : node as CreateIndex) is { } index
                    ? new CapabilityNotSupportedException(
                        provider.Id, node.Name, capability, index.Table, "Index '" + index.Index + "'.")
                    : new CapabilityNotSupportedException(provider.Id, node.Name, capability);
    }

    private static void Walk(Node node, Action<Node> visit)
    {
        visit(node);
        foreach (var child in node.Children()) Walk(child, visit);
    }
}
