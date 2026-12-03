namespace Neemle.OrmLite;

/// <summary>The outcome of a buffered table read: the columns and every row that was read.</summary>
public sealed class TableReadResult
{
    internal TableReadResult(TableSchema schema, IReadOnlyList<TableRow> rows)
    {
        Schema = schema;
        Rows = rows;
    }

    /// <summary>The columns of the table, in the catalogue's order.</summary>
    public TableSchema Schema { get; }

    /// <summary>The rows, in the order the engine returned them (or the order the read asked for).</summary>
    public IReadOnlyList<TableRow> Rows { get; }
}
