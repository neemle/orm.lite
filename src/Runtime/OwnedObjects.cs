using System.Collections.Concurrent;
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite;

// The objects the library installs for row history are named differently on each provider, and a migration must not
// drop them. A provider assembly registers one rule under its provider id; DdlCompiler runs the rule of the provider
// id on every node of every operation it validates or compiles, which is the path every migration takes whether or not
// the provider hands the runner a planner of its own.
internal static class OwnedObjects
{
    private static readonly ConcurrentDictionary<string, Func<Node, (string Kind, string Name)?>> Rules = new(StringComparer.Ordinal);

    internal static void Register(string providerId, Func<Node, (string Kind, string Name)?> rule) => Rules[providerId] = rule;

    internal static void Check(Node node, ISqlProvider provider)
    {
        if (Rules.TryGetValue(provider.Id, out var rule) && rule(node) is { } owned)
            throw owned.Kind == LibraryOwnedObjectException.TableKind
                ? new LibraryOwnedObjectException(provider.Id, owned.Kind, owned.Name, node.Name)
                : new LibraryOwnedObjectException(provider.Id, owned.Kind, owned.Name);
    }

    // The tables the library keeps for itself on every provider: the migration history and the row history. A provider adds
    // its own (SQLite keeps an object-marker table). The operations that remove a constraint are refused for them, and so is the
    // add of a named table-level constraint (ORML-286); AddForeignKey is not (shipped, ORML-277).
    internal static readonly IReadOnlyList<string> LibraryTables = [MigrationRunner.HistoryTable, RowHistoryDdl.TableName];

    internal static string? TableOfConstraintDrop(Node node) => node switch
    {
        DropConstraint drop => drop.Table,
        DropForeignKey drop => drop.Table,
        AddConstraint add => add.Table,
        _ => null,
    };
}
