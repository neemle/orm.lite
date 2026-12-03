namespace Neemle.OrmLite;

/// <summary>
/// What a whole-row table read (<see cref="OrmContext.ReadTableAsync"/>, <see cref="OrmContext.StreamTableAsync"/>) takes
/// besides the table's name: every property is optional, and none takes text that would reach the statement as syntax.
/// </summary>
public sealed class TableReadOptions
{
    /// <summary>
    /// The rows to read, as a typed predicate over the table's columns (every column it names must exist in the table, or
    /// the read is refused by that name before the data statement runs). Null reads every row.
    /// </summary>
    public ColumnPredicate? Where { get; init; }

    /// <summary>
    /// The order of the rows, term by term in the caller's order; a column is named as the table spells it, and a NULL
    /// sorts last on both providers. Without it the rows come in the engine's own order, which is not stable: a page or an
    /// export that must be repeatable gives an order (the key columns are the natural one).
    /// </summary>
    public IReadOnlyList<TableOrder>? OrderBy { get; init; }

    /// <summary>The most rows to read, at least 0 (0 reads none); null reads them all.</summary>
    public int? Limit { get; init; }

    /// <summary>The rows to skip before the first one that is read, at least 0.</summary>
    public int Offset { get; init; }
}

/// <summary>One term of the order of a table read: a column of the table and the direction.</summary>
/// <param name="Column">The column's name, as the table spells it (a provider that folds the case of names accepts any case).</param>
/// <param name="Descending">True for the greatest value first.</param>
public readonly record struct TableOrder(string Column, bool Descending = false);
