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
            throw new LibraryOwnedObjectException(provider.Id, owned.Kind, owned.Name);
    }
}
