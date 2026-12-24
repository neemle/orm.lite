using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Sqlite;

// The tables the library keeps for itself on SQLite are owned: a migration neither changes their constraints nor their
// rows. The rule is registered with the runtime under the provider id and runs for every node DdlCompiler reaches.
internal static class SqliteOwnedObjects
{
    // The tables the library keeps for itself on SQLite: its migration history and its object markers. A constraint of
    // one of them is not dropped by a migration, whatever its kind, and its rows are not changed by one.
    private static bool IsLibraryTable(string table) =>
        OwnedObjects.LibraryTables.Append(SqliteDataLiterals.MarkerTable).Any(owned => SqliteNames.Same(owned, table));

    internal static (string Kind, string Name)? Rule(Node node) =>
        OwnedObjects.TableOfRefusedChange(node) is { } table && IsLibraryTable(table)
            ? (LibraryOwnedObjectException.TableKind, table)
            : null;
}

// SQLite folds the case of ASCII letters in an identifier and of nothing else; the one implementation of that fold is AsciiNames
// of the Runtime (ORML-286), which the neutral duplicate-name rule shares.
internal static class SqliteNames
{
    internal static bool Same(string left, string right) => AsciiNames.Same(left, right);
}
