using System.Collections;

namespace Neemle.OrmLite;

/// <summary>
/// One row of a table read: a value for each column of <see cref="Schema"/>, in the same order, addressable by position and by
/// name. A stored NULL is null; every other value is of the CLR type the column's <see cref="TableColumnInfo.Kind"/> names.
/// A byte array is the row's own buffer: copy it before changing it.
/// </summary>
public sealed class TableRow : IReadOnlyList<object?>
{
    private readonly object?[] _values;

    internal TableRow(TableSchema schema, object?[] values)
    {
        Schema = schema;
        _values = values;
    }

    /// <summary>The columns of the read, shared by every row of it.</summary>
    public TableSchema Schema { get; }

    /// <summary>The number of columns.</summary>
    public int Count => _values.Length;

    /// <summary>The value at a position of <see cref="Schema"/>.</summary>
    public object? this[int ordinal] => _values[ordinal];

    /// <summary>The value of a column, by the name the table spells it; a name the table does not have is a <see cref="KeyNotFoundException"/>.</summary>
    public object? this[string column] => Schema.IndexOf(column) is var ordinal and >= 0
        ? _values[ordinal]
        : throw new KeyNotFoundException("the table '" + Schema.Table + "' has no column '" + column + "'.");

    /// <summary>The column names and their values, in the order of the columns.</summary>
    public IEnumerable<KeyValuePair<string, object?>> Pairs
    {
        get
        {
            for (var i = 0; i < _values.Length; i++) yield return new(Schema.Columns[i].Name, _values[i]);
        }
    }

    /// <inheritdoc />
    public IEnumerator<object?> GetEnumerator() => ((IEnumerable<object?>)_values).GetEnumerator();

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    /// <summary>Names the table and the number of fields; it never prints a value, so a row that reaches a log leaks nothing.</summary>
    public override string ToString() => "row of '" + Schema.Table + "' (" + _values.Length + " fields)";
}
