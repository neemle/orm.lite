namespace Neemle.OrmLite.Sqlite;

internal static class SqliteLibraryTables
{
    internal static bool Holds(string table) => OwnedObjects.LibraryTables
        .Append(SqliteDataLiterals.MarkerTable)
        .Append(SqliteDataLiterals.SequenceTable)
        .Any(owned => SqliteNames.Same(owned, table));
}
