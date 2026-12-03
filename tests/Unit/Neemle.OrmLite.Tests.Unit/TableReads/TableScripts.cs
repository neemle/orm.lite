using System.Data;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.TableReads;

/// <summary>One column of a scripted table: its name, the native type text the catalogue reports, and whether it is NOT NULL.</summary>
public sealed record ScriptColumn(string Name, string Type, bool NotNull = false, string? Clauses = null);

/// <summary>
/// The catalogue of one table of either provider, scripted at the row level as the provider's own queries ask for it: PostgreSQL
/// through pg_class and pg_attribute, SQLite through its schema table and the table_xinfo pragma, and the stored CREATE text of
/// the table. The rows of the data statement come last. Nothing here is an ISchemaCatalog double.
/// </summary>
public static class TableScripts
{
    public static ISqlProvider Provider(string engine) => engine == "sqlite" ? SqliteProvider.Instance : PostgresProvider.Instance;

    public static DataTable Data(IReadOnlyList<(string Name, Type Type)> columns, params object?[][] rows)
    {
        var table = new DataTable();
        foreach (var (name, type) in columns) table.Columns.Add(name, type);
        foreach (var row in rows) table.Rows.Add(row.Select(v => v ?? DBNull.Value).ToArray());
        return table;
    }

    // The CREATE text SQLite would store for the table, one column definition per column, with the clauses a test gives.
    public static string Create(string table, IReadOnlyList<ScriptColumn> columns) =>
        "CREATE TABLE " + Quoted(table) + " (" + string.Join(", ", columns.Select(c =>
            Quoted(c.Name) + " " + c.Type + (c.NotNull ? " NOT NULL" : "") + (c.Clauses is null ? "" : " " + c.Clauses))) + ")";

    private static string Quoted(string name) => "\"" + name.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";

    public static Func<string, DataTable?> For(string engine, string table, IReadOnlyList<ScriptColumn> columns, DataTable? data = null,
        bool exists = true, string? createText = null) => engine == "sqlite"
        ? Sqlite(table, columns, data, exists, createText)
        : Postgres(columns, data, exists);

    public static Func<string, DataTable?> Postgres(IReadOnlyList<ScriptColumn> columns, DataTable? data = null, bool exists = true) => text =>
    {
        if (text.Contains("to_regclass", StringComparison.Ordinal) && text.Contains("EXISTS", StringComparison.Ordinal))
            return Data([("exists", typeof(bool))], [exists]);
        if (text.Contains("\"pg_attribute\"", StringComparison.Ordinal))
            return Data([("attnum", typeof(short)), ("attname", typeof(string)), ("type", typeof(string)), ("attnotnull", typeof(bool))],
                columns.Select((c, i) => (object?[])[(short)(i + 1), c.Name, c.Type, c.NotNull]).ToArray());
        if (text.Contains("\"pg_index\"", StringComparison.Ordinal))
            return Data([("indkey", typeof(string)), ("indnkeyatts", typeof(int))]);
        return data;
    };

    public static Func<string, DataTable?> Sqlite(string table, IReadOnlyList<ScriptColumn> columns, DataTable? data = null,
        bool exists = true, string? createText = null) => text =>
    {
        if (text.Contains("\"sqlite_schema\"", StringComparison.Ordinal))
            return Data([("type", typeof(string)), ("name", typeof(string)), ("tbl_name", typeof(string)), ("sql", typeof(string))],
                // The schema also lists an index of the table and another table, which a read of this table must not mistake for it.
                [.. exists ? [["table", table, table, createText ?? Create(table, columns)]] : Array.Empty<object?[]>(),
                    ["index", "other_ix", table, "CREATE INDEX \"other_ix\" ON " + Quoted(table) + " (\"x\")"],
                    ["table", "other", "other", "CREATE TABLE \"other\" (\"x\" integer)"]]);
        if (text.StartsWith("PRAGMA table_xinfo", StringComparison.Ordinal))
            return Data([("cid", typeof(long)), ("name", typeof(string)), ("type", typeof(string)), ("notnull", typeof(long)),
                    ("dflt_value", typeof(string)), ("pk", typeof(long)), ("hidden", typeof(long))],
                columns.Select((c, i) => (object?[])[(long)i, c.Name, c.Type, c.NotNull ? 1L : 0L, null, 0L, 0L]).ToArray());
        return data;
    };

    // A command that is neither a catalogue read nor the PRAGMA of one: the one data statement of a read.
    public static bool IsData(string text) => TableDatabase.IsData(text);
}
