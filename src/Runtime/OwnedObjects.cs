using System.Collections.Concurrent;
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite;

// The objects the library installs for row history are named differently on each provider, and a migration must not
// drop them. A provider assembly registers one rule under its provider id and its serializer carries the same rule
// (IOwnedNameSource). The rule that holds for a provider is the union of the two: the rule registered under the id the
// provider reports, then the rule of the serializer it forwards. DdlCompiler resolves that rule once per operation and
// runs it on every node it validates or compiles, which is the path a migration takes when the provider hands the
// runner no planner of its own; a provider that does hand one out is held to the same rule by the runner before its
// planner, which validates for the provider it was made for, sees the operations.
internal static class OwnedObjects
{
    private static readonly ConcurrentDictionary<string, Func<Node, (string Kind, string Name)?>> Rules = new(StringComparer.Ordinal);

    internal static void Register(string providerId, Func<Node, (string Kind, string Name)?> rule) => Rules[providerId] = rule;

    // True while the typed statement executor asks a planner to validate a data node: the owned-table rule guards migrations only, so
    // what the executor borrows from the planner (identifier limit, SQLite's a/A rule) is borrowed without it. Per thread, and the
    // validation is synchronous.
    [ThreadStatic]
    private static bool t_suspended;

    internal static void Suspended(Action validate)
    {
        var before = t_suspended;
        t_suspended = true;
        try { validate(); }
        finally { t_suspended = before; }
    }

    // The rule that holds for a provider, resolved once per operation by the caller: the union of the rule registered
    // under the provider id, asked first, and the rule of the provider's own serializer when that is a source of one
    // (ORML-434). A wrapper that reports another id and forwards the shipped serializer is held to the same names, and
    // so is one that reports the id of a shipped provider and forwards the serializer of the other. The serializer is
    // made when a node the id rule leaves unnamed asks for it, and at most once: no serializer is made for a node the
    // id rule names. A serializer that is not a source of names (a decorator over a shipped one, or none) is still
    // made when the id rule leaves a node unnamed, but nothing is read from it.
    // Null while a data node is validated for the typed statement executor.
    internal static Func<Node, (string Kind, string Name)?>? RuleFor(ISqlProvider provider)
    {
        if (t_suspended) return null;
        Rules.TryGetValue(provider.Id, out var byId);
        var bySerializer = new Lazy<Func<Node, (string Kind, string Name)?>?>(
            () => (provider.CreateSerializer() as IOwnedNameSource)?.OwnedNameRule, LazyThreadSafetyMode.None);
        return node => byId?.Invoke(node) ?? bySerializer.Value?.Invoke(node);
    }

    // The same rule, resolved when the first node needs it: the argument refusals of Check come first for a provider
    // whose serializer cannot be made yet, as they did before the rule followed the serializer.
    internal static Lazy<Func<Node, (string Kind, string Name)?>?> LazyRuleFor(ISqlProvider provider) =>
        new(() => RuleFor(provider), LazyThreadSafetyMode.None);

    internal static void Check(Node node, ISqlProvider provider, Func<Node, (string Kind, string Name)?>? rule)
    {
        if (rule?.Invoke(node) is not { } owned) return;
        throw owned.Kind != LibraryOwnedObjectException.TableKind
            ? new LibraryOwnedObjectException(provider.Id, owned.Kind, owned.Name)
            : TableOfDataWrite(node) is not null
                ? new LibraryOwnedObjectException(provider.Id, owned.Kind, owned.Name, node.Name, "rows")
                : new LibraryOwnedObjectException(provider.Id, owned.Kind, owned.Name, node.Name);
    }

    // The tables the library keeps for itself on every provider: the migration history and the row history. A provider adds
    // its own (SQLite keeps an object-marker table). The operations that remove a constraint are refused for them, and so is the
    // add of a named table-level constraint (ORML-286; AddForeignKey is not, shipped ORML-277) and of a column that carries a check
    // (ORML-281), and so are the two set-based
    // data writes (ORML-284): the existing InsertData and IN-list DeleteData are not, because the runner writes its own
    // history through those nodes.
    internal static readonly IReadOnlyList<string> LibraryTables = [MigrationRunner.HistoryTable, RowHistoryDdl.TableName];

    internal static string? TableOfConstraintDrop(Node node) => node switch
    {
        DropConstraint drop => drop.Table,
        DropForeignKey drop => drop.Table,
        AddConstraint add => add.Table,
        AddColumn { Column.Check: not null } add => add.Table,
        _ => null,
    };

    // ORML-284: the table whose rows a set-based data write of a migration changes. ONE helper for every such node (a later
    // node adds its arm here and never a second rule): ORML-285 added the target of an InsertSelect (a library table may be a
    // source, never the target).
    internal static string? TableOfDataWrite(Node node) => node switch
    {
        UpdateData update => update.Table,
        DeleteDataWhere delete => delete.Table,
        InsertSelect insert => insert.Table,
        _ => null,
    };

    // The table of a node a migration may not apply to a library table: what both provider rules call.
    internal static string? TableOfRefusedChange(Node node) => TableOfConstraintDrop(node) ?? TableOfDataWrite(node);
}
