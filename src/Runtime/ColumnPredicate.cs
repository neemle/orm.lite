using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite;

/// <summary>
/// A condition over the columns of a table that a migration names as text: comparisons of two terms, tests for a missing
/// value, a list of values, and their combination with and, or and not. It is built through the factories only, from
/// <see cref="ColumnValue"/> terms, so a caller's text reaches the statement as a typed literal or a quoted name and never as
/// syntax. Predicates are immutable and equal when they stand for the same tree; <c>&amp;</c>, <c>|</c> and <c>!</c> combine them.
/// </summary>
public sealed class ColumnPredicate : IEquatable<ColumnPredicate>
{
    private readonly Node _node;

    internal ColumnPredicate(Node node) => _node = node;

    /// <summary>True when the two terms are equal; a missing value is never equal, so a null literal is refused (use IsNull).</summary>
    public static ColumnPredicate Equal(ColumnValue left, ColumnValue right) => Comparison(CompareOp.Equal, left, right);

    /// <summary>True when the two terms differ.</summary>
    public static ColumnPredicate NotEqual(ColumnValue left, ColumnValue right) => Comparison(CompareOp.NotEqual, left, right);

    /// <summary>True when the left term is less than the right one.</summary>
    public static ColumnPredicate Less(ColumnValue left, ColumnValue right) => Comparison(CompareOp.Less, left, right);

    /// <summary>True when the left term is less than or equal to the right one.</summary>
    public static ColumnPredicate LessOrEqual(ColumnValue left, ColumnValue right) => Comparison(CompareOp.LessOrEqual, left, right);

    /// <summary>True when the left term is greater than the right one.</summary>
    public static ColumnPredicate Greater(ColumnValue left, ColumnValue right) => Comparison(CompareOp.Greater, left, right);

    /// <summary>True when the left term is greater than or equal to the right one.</summary>
    public static ColumnPredicate GreaterOrEqual(ColumnValue left, ColumnValue right) => Comparison(CompareOp.GreaterOrEqual, left, right);

    /// <summary>True when the term has no value.</summary>
    public static ColumnPredicate IsNull(ColumnValue value) => new(new Nodes.IsNull(ColumnValue.Operand(value, nameof(value))));

    /// <summary>True when the term has a value.</summary>
    public static ColumnPredicate IsNotNull(ColumnValue value) => new(new Nodes.IsNotNull(ColumnValue.Operand(value, nameof(value))));

    /// <summary>True when the term equals one of the items; at least one is given, and neither the term nor an item is the null literal.</summary>
    public static ColumnPredicate In(ColumnValue value, params ColumnValue[] items)
    {
        var operand = ColumnValue.Comparand(value, nameof(value));
        if (items is null) throw new ArgumentNullException(nameof(items));
        if (items.Length == 0) throw new ArgumentException("a list of values needs at least one item.", nameof(items));
        var nodes = new Node[items.Length];
        for (var i = 0; i < items.Length; i++) nodes[i] = ColumnValue.Comparand(items[i], nameof(items) + "[" + i + "]");
        return new ColumnPredicate(new InList(operand, NodeList.Of(nodes)));
    }

    /// <summary>True when every operand is; at least one is given. Several fold from the left, so the first two combine first.</summary>
    public static ColumnPredicate And(params ColumnPredicate[] operands) => Fold(operands, (l, r) => new And(l, r));

    /// <summary>True when any operand is; at least one is given. Several fold from the left, so the first two combine first.</summary>
    public static ColumnPredicate Or(params ColumnPredicate[] operands) => Fold(operands, (l, r) => new Or(l, r));

    /// <summary>True when the operand is not (a missing value stays unknown, as in the database).</summary>
    public static ColumnPredicate Not(ColumnPredicate operand) =>
        new(new Not((operand ?? throw new ArgumentNullException(nameof(operand))).ToNode()));

    /// <summary>The predicate that is always true, for an operation that is meant to cover every row.</summary>
    public static ColumnPredicate Always() => new(new BoolLit(true));

    /// <summary>Both predicates: <see cref="And(ColumnPredicate[])"/> of the two.</summary>
    public static ColumnPredicate operator &(ColumnPredicate left, ColumnPredicate right) => And(left, right);

    /// <summary>Either predicate: <see cref="Or(ColumnPredicate[])"/> of the two.</summary>
    public static ColumnPredicate operator |(ColumnPredicate left, ColumnPredicate right) => Or(left, right);

    /// <summary>The opposite predicate: <see cref="Not(ColumnPredicate)"/> of it.</summary>
    public static ColumnPredicate operator !(ColumnPredicate operand) => Not(operand);

    /// <summary>The tree the predicate stands for, for a node-level API; it is built here, never taken from a caller.</summary>
    public Node ToNode() => _node;

    /// <inheritdoc />
    public bool Equals(ColumnPredicate? other) => other is not null && _node.Equals(other._node);

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is ColumnPredicate other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => _node.GetHashCode();

    /// <inheritdoc />
    public override string ToString() => _node.ToString();

    private static ColumnPredicate Comparison(CompareOp op, ColumnValue left, ColumnValue right) =>
        new(new Compare(op, ColumnValue.Comparand(left, nameof(left)), ColumnValue.Comparand(right, nameof(right))));

    private static ColumnPredicate Fold(ColumnPredicate[] operands, Func<Node, Node, Node> join)
    {
        if (operands is null) throw new ArgumentNullException(nameof(operands));
        if (operands.Length == 0) throw new ArgumentException("at least one predicate is needed.", nameof(operands));
        var nodes = new Node[operands.Length];
        for (var i = 0; i < operands.Length; i++)
            nodes[i] = (operands[i] ?? throw new ArgumentNullException(nameof(operands) + "[" + i + "]")).ToNode();
        var folded = nodes[0];
        for (var i = 1; i < nodes.Length; i++) folded = join(folded, nodes[i]);
        return operands.Length == 1 ? operands[0] : new ColumnPredicate(folded);
    }
}
