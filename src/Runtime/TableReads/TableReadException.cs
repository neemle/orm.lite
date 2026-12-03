namespace Neemle.OrmLite;

/// <summary>Why a table read was refused or failed; new values are appended.</summary>
public enum TableReadError
{
    /// <summary>The name is not a table of the database (an absent name, a view or an object of the engine).</summary>
    UnknownTable,

    /// <summary>A column named by the predicate or the order is not a column of the table.</summary>
    UnknownColumn,

    /// <summary>A column of the table has a native type the read does not map, so the table cannot be read whole.</summary>
    UnsupportedColumnType,

    /// <summary>A stored value does not fit the CLR type of its column's kind (an exact decimal out of range, a boolean that is neither 0 nor 1).</summary>
    UnreadableValue,
}

/// <summary>
/// A table read that the database's own catalogue or data refused. The message names the table and the column and never a
/// stored value, so an exception that reaches a log leaks no data.
/// </summary>
public sealed class TableReadException : InvalidOperationException
{
    internal TableReadException(TableReadError error, string table, string? column, string message, Exception? cause = null)
        : base(message, cause)
    {
        Error = error;
        Table = table;
        Column = column;
    }

    /// <summary>The reason.</summary>
    public TableReadError Error { get; }

    /// <summary>The table that was read.</summary>
    public string Table { get; }

    /// <summary>The column the refusal is about, or null when it is about the table.</summary>
    public string? Column { get; }
}
