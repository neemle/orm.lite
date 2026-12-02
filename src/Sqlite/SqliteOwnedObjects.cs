using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Sqlite;

// The triggers row history installs on SQLite are the exact pair of SqliteHistorySpec.TriggerNames(table), compared as
// SQLite compares names (ASCII case folded, nothing else). Refusing the pair of the STATED table is sound only together
// with the rule of DropTriggerAsync that a trigger is dropped only when it sits on the stated table: a history trigger
// of table T sits on T, so any DropTrigger that can reach it states T. A user trigger that merely starts with the
// history prefix is not owned and stays droppable. The rule is registered with the runtime under the provider id and
// runs for every node DdlCompiler reaches.
internal static class SqliteOwnedObjects
{
    private const string TriggerKind = "trigger";

    // The tables the library keeps for itself on SQLite: its migration history, its row history and its object markers. A
    // constraint of one of them is not dropped by a migration, whatever its kind, and its rows are not changed by one.
    private static bool IsLibraryTable(string table) =>
        OwnedObjects.LibraryTables.Append(SqliteDataLiterals.MarkerTable).Any(owned => SqliteNames.Same(owned, table));

    internal static (string Kind, string Name)? Rule(Node node) =>
        node is DropTrigger drop && SqliteHistorySpec.TriggerNames(drop.Table).Any(name => SqliteNames.Same(name, drop.Trigger))
            ? (TriggerKind, drop.Trigger)
            : OwnedObjects.TableOfRefusedChange(node) is { } table && IsLibraryTable(table)
                ? (LibraryOwnedObjectException.TableKind, table)
                : null;
}

// SQLite folds the case of ASCII letters in an identifier and of nothing else, so a name is the same name only when
// it matches under that fold; the invariant or ordinal ignore-case comparisons of .NET also fold other letters.
internal static class SqliteNames
{
    internal static bool Same(string left, string right)
    {
        if (left.Length != right.Length) return false;
        for (var i = 0; i < left.Length; i++)
            if (left[i] != right[i] && Fold(left[i]) != Fold(right[i])) return false;
        return true;
    }

    private static char Fold(char c) => c is >= 'A' and <= 'Z' ? (char)(c + ('a' - 'A')) : c;
}
