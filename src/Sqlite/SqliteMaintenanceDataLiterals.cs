namespace Neemle.OrmLite.Sqlite;

// The invariant pieces of the sentence a foreign-key finding carries:
// "<table> row <rowid> references a missing row in <parent> (foreign key <fkid>)".
internal static class SqliteMaintenanceDataLiterals
{
    internal const string Row = " row ";

    internal const string References = " references a missing row in ";

    internal const string ForeignKey = " (foreign key ";

    internal const string End = ")";

    // The one row integrity_check returns for a sound database.
    internal const string Sound = "ok";

    // The catalog row test of a table-scope ANALYZE or REINDEX: a table or view of the main schema by that name, ASCII
    // case-insensitive as SQLite resolves identifiers. An index, an eponymous virtual table and sqlite_master have no
    // such row.
    internal const string TableExists =
        "SELECT 1 FROM main.sqlite_schema WHERE type IN ('table', 'view') AND name = $table COLLATE NOCASE LIMIT 1";

    internal const string TableParameter = "$table";
}
