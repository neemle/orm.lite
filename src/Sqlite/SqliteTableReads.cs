using System.Data.Common;
using System.Globalization;

namespace Neemle.OrmLite.Sqlite;

// ORML-291: what a whole-row read of a table named at run time takes from SQLite. The engine types a column by affinity, from
// the DECLARED type text, so the kind of a column is the engine's own rule applied to that text (datatype3, section 3.1), in
// this order, after the two kinds the library's own DDL writes into the stored definition of a text column: a decimal (the
// orm_decimal collation) and a JSON document (the json_valid check). A uuid, a timestamp and a date are declared text, so they
// are read as the canonical text the library wrote; the declared type alone cannot tell them from text.
internal sealed class SqliteTableReads(SqliteProvider provider) : ITableReads
{
    private const string EnginePrefix = "sqlite_";

    // Case folds ASCII letters and nothing else, as the engine does for a name.
    private sealed class NameComparer : IEqualityComparer<string>
    {
        public bool Equals(string? left, string? right) => left is null || right is null ? left == right : SqliteNames.Same(left, right);

        public int GetHashCode(string name)
        {
            var hash = new HashCode();
            foreach (var c in name) hash.Add(c is >= 'A' and <= 'Z' ? (char)(c + ('a' - 'A')) : c);
            return hash.ToHashCode();
        }
    }

    public IEqualityComparer<string> Names { get; } = new NameComparer();

    public TableOwner OwnerOf(string table) =>
        table.StartsWith(EnginePrefix, StringComparison.OrdinalIgnoreCase) ? TableOwner.Engine
        : OwnedObjects.LibraryTables.Append(SqliteDataLiterals.MarkerTable).Any(owned => SqliteNames.Same(owned, table)) ? TableOwner.Library
        : TableOwner.None;

    public async Task<IReadOnlyList<TableColumnPlan>> PlanColumnsAsync(
        string table, IReadOnlyList<CatalogColumn> columns, DbConnection connection, DbTransaction? transaction,
        CancellationToken ct)
    {
        var catalog = new SqliteCatalog(provider, connection, transaction);
        var stored = SqliteCatalog.TableOf(await catalog.ObjectsAsync(ct), table);
        var definitions = stored is null ? [] : SqliteSqlText.ParseTable(stored.Sql).Definitions
            .Where(d => d.Kind == DefinitionKind.Column).ToList();
        var plans = new List<TableColumnPlan>(columns.Count);
        foreach (var column in columns)
        {
            var clauses = ClausesOf(definitions.FirstOrDefault(d => SqliteNames.Same(d.Name!, column.Name)), table, column.Name);
            var (kind, read) = Plan(column.NativeType, clauses)
                ?? throw new TableReadException(TableReadError.UnsupportedColumnType, table, column.Name,
                    $"column '{column.Name}' of table '{table}' is declared '{column.NativeType}', which a whole-row read does not map; nothing was read.");
            plans.Add(new TableColumnPlan(new TableColumnInfo(column.Name, column.NativeType, column.Nullable, kind), read));
        }
        return plans;
    }

    // The clauses of the stored definition of one column; a definition that SqliteColumnText refuses (a clause outside its
    // allow-list) does not fail the read: its decimal and JSON kinds are then unknown and the column reads as its declared type.
    private static IReadOnlyList<ColumnClause> ClausesOf(TableDefinition? definition, string table, string column)
    {
        if (definition is null) return [];
        try { return SqliteColumnText.Split(definition, string.Format(CultureInfo.InvariantCulture, SqliteTableReadDataLiterals.Where, column, table)).Clauses; }
        catch (NotSupportedException) { return []; }
    }

    private static (TableValueKind Kind, Func<DbDataReader, int, object?> Read)? Plan(string declared, IReadOnlyList<ColumnClause> clauses)
    {
        if (clauses.Any(c => c.Kind == ColumnClauseKind.Collate && string.Equals(c.Detail, SqliteDecimal.Collation, StringComparison.OrdinalIgnoreCase)))
            return (TableValueKind.Decimal, static (r, i) => decimal.Parse(r.GetString(i), ScalarValue.DecimalStyle, CultureInfo.InvariantCulture));
        if (clauses.Any(c => c.Kind == ColumnClauseKind.Check && c.Detail.Split(' ').Contains(SqliteJsonDataLiterals.ValidityFunction, StringComparer.OrdinalIgnoreCase)))
            return (TableValueKind.Json, static (r, i) => Jsonb.FromStorage(r.GetString(i)));
        var type = declared.Trim();
        bool Has(string part) => type.Contains(part, StringComparison.OrdinalIgnoreCase);
        if (string.Equals(type, "boolean", StringComparison.OrdinalIgnoreCase))
            return (TableValueKind.Boolean, static (r, i) => r.GetInt64(i) is var flag and (0 or 1) ? flag == 1 : throw new InvalidCastException());
        if (Has("INT")) return (TableValueKind.Int64, static (r, i) => r.GetInt64(i));
        if (Has("CHAR") || Has("CLOB") || Has("TEXT")) return (TableValueKind.Text, static (r, i) => r.GetString(i));
        if (Has("BLOB")) return (TableValueKind.Bytes, static (r, i) => r.GetFieldValue<byte[]>(i));
        if (Has("REAL") || Has("FLOA") || Has("DOUB")) return (TableValueKind.Double, static (r, i) => r.GetDouble(i));
        return null;
    }
}
