namespace Neemle.OrmLite.Tests.Unit.Gaps.SqliteMigrationPlanner;

// The catalogue commands of the unit and the rows they answer, in the column order the engine gives.
internal static class Catalogue
{
    internal const string Schema =
        "SELECT \"type\", \"name\", \"tbl_name\", \"sql\" FROM \"sqlite_schema\" WHERE \"sql\" IS NOT NULL ORDER BY \"rowid\" ASC";

    internal const string SchemaOfOneTable =
        "SELECT \"type\", \"name\", \"tbl_name\", \"sql\" FROM \"sqlite_schema\" WHERE \"sql\" IS NOT NULL "
        + "AND lower(\"tbl_name\") = lower(@p0) ORDER BY \"rowid\" ASC";

    internal const string EnforcementOff = "PRAGMA foreign_keys = OFF";

    internal const string EnforcementOn = "PRAGMA foreign_keys = ON";

    internal const string ForeignKeyCheck = "PRAGMA foreign_key_check";

    internal const string MarkerTableDdl =
        "CREATE TABLE IF NOT EXISTS \"orm_object_markers\" "
        + "(\"object_key\" text NOT NULL PRIMARY KEY, \"marker\" text NOT NULL)";

    internal static string Columns(string table) => $"PRAGMA table_xinfo(\"{table}\")";

    internal static string Indexes(string table) => $"PRAGMA index_list(\"{table}\")";

    internal static string Members(string index) => $"PRAGMA index_info(\"{index}\")";

    internal static string Terms(string index) => $"PRAGMA index_xinfo(\"{index}\")";

    internal static string KeysOf(string table) => $"PRAGMA foreign_key_list(\"{table}\")";

    internal static string Marker(string key) =>
        $"SELECT \"marker\" FROM \"orm_object_markers\" WHERE lower(\"object_key\") = lower('{key}') ORDER BY \"rowid\" DESC LIMIT 1";

    internal static string Forget(string key) =>
        $"DELETE FROM \"orm_object_markers\" WHERE lower(\"object_key\") = lower('{key}')";

    internal static string[] Remember(string key, string value) =>
    [
        MarkerTableDdl,
        Forget(key),
        $"INSERT INTO \"orm_object_markers\" (\"object_key\", \"marker\") VALUES ('{key}', '{value}')",
    ];

    internal static object?[] Table(string name, string sql) => ["table", name, name, sql];

    internal static object?[] IndexObject(string name, string table, string sql) => ["index", name, table, sql];

    internal static object?[] View(string name, string sql) => ["view", name, name, sql];

    internal static object?[] Trigger(string name, string table, string sql) => ["trigger", name, table, sql];

    internal static object?[] MarkerTable() => Table(
        "orm_object_markers",
        "CREATE TABLE \"orm_object_markers\" (\"object_key\" text NOT NULL PRIMARY KEY, \"marker\" text NOT NULL)");

    // table_xinfo: cid, name, type, notnull, dflt_value, pk, hidden.
    internal static object?[] Column(string name, int key = 0) => [0L, name, "integer", 0L, null, (long)key, 0L];

    // index_list: seq, name, unique, origin, partial.
    internal static object?[] Listed(string name, bool unique = false, string origin = "c", bool partial = false) =>
        [0L, name, unique ? 1L : 0L, origin, partial ? 1L : 0L];

    // index_info: seqno, cid, name (null for an expression).
    internal static object?[] Member(string? name) => [0L, name is null ? -2L : 0L, name];

    // index_xinfo: seqno, cid, name, desc, coll, key.
    internal static object?[] Term(long position, string? name, bool key = true) =>
        [position, 0L, name, 0L, "BINARY", key ? 1L : 0L];

    // foreign_key_list: id, seq, table, from, to, on_update, on_delete, match.
    internal static object?[] Reference(string table, string from, string? to) =>
        [0L, 0L, table, from, to, "NO ACTION", "NO ACTION", "NONE"];
}
