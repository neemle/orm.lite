using System.Data.Common;
using System.Text;

namespace Neemle.OrmLite.Postgres;

// ORML-291: what a whole-row read of a table named at run time takes from PostgreSQL. The native type is the catalogue's
// format_type text; a parenthesised modifier ("numeric(12,2)", "timestamp(3) with time zone", "character varying(20)") is
// stripped before the lookup, and every type the map does not hold (an array, an enum, a domain, interval, money, a range) is
// refused by the name of its column rather than converted.
internal sealed class PostgresTableReads : ITableReads
{
    internal static readonly PostgresTableReads Instance = new();

    private static readonly Dictionary<string, (TableValueKind Kind, Func<DbDataReader, int, object?> Read)> Map = new(StringComparer.Ordinal)
    {
        ["smallint"] = (TableValueKind.Int16, static (r, i) => r.GetInt16(i)),
        ["integer"] = (TableValueKind.Int32, static (r, i) => r.GetInt32(i)),
        ["bigint"] = (TableValueKind.Int64, static (r, i) => r.GetInt64(i)),
        ["real"] = (TableValueKind.Single, static (r, i) => r.GetFloat(i)),
        [PostgresTableReadDataLiterals.DoublePrecision] = (TableValueKind.Double, static (r, i) => r.GetDouble(i)),
        ["numeric"] = (TableValueKind.Decimal, static (r, i) => r.GetDecimal(i)),
        ["boolean"] = (TableValueKind.Boolean, static (r, i) => r.GetBoolean(i)),
        ["text"] = (TableValueKind.Text, static (r, i) => r.GetString(i)),
        [PostgresTableReadDataLiterals.CharacterVarying] = (TableValueKind.Text, static (r, i) => r.GetString(i)),
        ["character"] = (TableValueKind.Text, static (r, i) => r.GetString(i)),
        ["uuid"] = (TableValueKind.Uuid, static (r, i) => r.GetGuid(i)),
        ["date"] = (TableValueKind.Date, static (r, i) => r.GetFieldValue<DateOnly>(i)),
        [PostgresTableReadDataLiterals.TimestampWithZone] = (TableValueKind.Timestamp, static (r, i) => r.GetDateTime(i)),
        [PostgresTableReadDataLiterals.TimestampWithoutZone] = (TableValueKind.Timestamp, static (r, i) => r.GetDateTime(i)),
        ["jsonb"] = (TableValueKind.Json, static (r, i) => Jsonb.FromStorage(r.GetString(i))),
        ["json"] = (TableValueKind.Json, static (r, i) => Jsonb.FromStorage(r.GetString(i))),
        ["bytea"] = (TableValueKind.Bytes, static (r, i) => r.GetFieldValue<byte[]>(i)),
    };

    // A quoted PostgreSQL identifier is case-sensitive, so a name is compared exactly.
    public IEqualityComparer<string> Names => StringComparer.Ordinal;

    public TableOwner OwnerOf(string table) =>
        OwnedObjects.LibraryTables.Contains(table, StringComparer.Ordinal) ? TableOwner.Library : TableOwner.None;

    public Task<IReadOnlyList<TableColumnPlan>> PlanColumnsAsync(
        string table, IReadOnlyList<CatalogColumn> columns, DbConnection connection, DbTransaction? transaction,
        CancellationToken ct)
    {
        var plans = new List<TableColumnPlan>(columns.Count);
        foreach (var column in columns)
        {
            if (!Map.TryGetValue(WithoutModifiers(column.NativeType), out var found))
                throw new TableReadException(TableReadError.UnsupportedColumnType, table, column.Name,
                    $"column '{column.Name}' of table '{table}' has the type '{column.NativeType}', which a whole-row read does not map; nothing was read.");
            plans.Add(new TableColumnPlan(new TableColumnInfo(column.Name, column.NativeType, column.Nullable, found.Kind), found.Read));
        }
        return Task.FromResult<IReadOnlyList<TableColumnPlan>>(plans);
    }

    // "timestamp(3) with time zone" is looked up as "timestamp with time zone": every parenthesised group is cut out.
    private static string WithoutModifiers(string nativeType)
    {
        var text = new StringBuilder(nativeType.Length);
        var depth = 0;
        foreach (var c in nativeType)
        {
            if (c == '(') depth++;
            else if (c == ')' && depth > 0) depth--;
            else if (depth == 0) text.Append(c);
        }
        return text.ToString().Trim();
    }
}
