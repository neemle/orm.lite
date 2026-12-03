namespace Neemle.OrmLite;

/// <summary>The columns of a table read, in the catalogue's order, shared by every row of the read.</summary>
public sealed class TableSchema
{
    private readonly Dictionary<string, int> _ordinals;

    internal TableSchema(string table, IReadOnlyList<TableColumnInfo> columns, IEqualityComparer<string> names)
    {
        Table = table;
        Columns = columns;
        _ordinals = new Dictionary<string, int>(columns.Count, names);
        for (var i = 0; i < columns.Count; i++) _ordinals.TryAdd(columns[i].Name, i);
    }

    /// <summary>The table's name, as the read was asked for it.</summary>
    public string Table { get; }

    /// <summary>The columns, in the order of the catalogue; a row holds one value per column in the same order.</summary>
    public IReadOnlyList<TableColumnInfo> Columns { get; }

    /// <summary>The position of a column, or -1 when the table has none of that name; names are compared the way the provider compares them.</summary>
    public int IndexOf(string column) => column is not null && _ordinals.TryGetValue(column, out var ordinal) ? ordinal : -1;
}
