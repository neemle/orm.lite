using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Postgres;

// The owned-object rule of PostgreSQL: the tables the library keeps. A quoted PostgreSQL identifier is case-sensitive,
// so the comparison is exact. The rule is registered with the runtime under the provider id and runs for every node
// DdlCompiler reaches.
internal static class PostgresOwnedObjects
{
    internal static (string Kind, string Name)? Rule(Node node) => node switch
    {
        _ when OwnedObjects.TableOfRefusedChange(node) is { } table && OwnedObjects.LibraryTables.Contains(table, StringComparer.Ordinal) =>
            (LibraryOwnedObjectException.TableKind, table),
        _ => null,
    };
}
