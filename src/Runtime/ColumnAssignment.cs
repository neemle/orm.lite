using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite;

/// <summary>
/// One entry of the SET list of <see cref="MigrationBuilder.UpdateData"/>: a column of the table and the <see cref="ColumnValue"/>
/// term it is set to. It is built through <see cref="Set"/> only and never accepts text meant for the SQL, so the statement it
/// makes carries a caller's text as a typed literal or as a quoted name. Assignments are immutable and equal when they stand
/// for the same tree.
/// </summary>
public sealed class ColumnAssignment : IEquatable<ColumnAssignment>
{
    private readonly Assignment _node;

    internal ColumnAssignment(Assignment node) => _node = node;

    /// <summary>
    /// Sets <paramref name="column"/> to <paramref name="value"/>. The term reads the row as it was before the statement, so
    /// two assignments may swap two columns. <see cref="ColumnValue.NullLiteral"/> assigns NULL.
    /// </summary>
    /// <param name="column">The column's name: not empty, with no NUL character and no lone surrogate.</param>
    /// <param name="value">The term the column is set to.</param>
    public static ColumnAssignment Set(string column, ColumnValue value) =>
        new(new Assignment(new ColumnRef(ColumnValue.Name(column, nameof(column))), ColumnValue.Operand(value, nameof(value))));

    /// <summary>The tree the assignment stands for, for a node-level API; it is built here, never taken from a caller.</summary>
    public Assignment ToNode() => _node;

    /// <inheritdoc />
    public bool Equals(ColumnAssignment? other) => other is not null && _node.Equals(other._node);

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is ColumnAssignment other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => _node.GetHashCode();

    /// <inheritdoc />
    public override string ToString() => _node.ToString();
}
