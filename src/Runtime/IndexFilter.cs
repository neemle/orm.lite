using System.Globalization;
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite;

public enum IndexFilterOp
{
    IsNull,
    NotNull,
    Equal,
    NotEqual,
    Less,
    LessOrEqual,
    Greater,
    GreaterOrEqual,
}

public readonly record struct IndexCondition(string Column, IndexFilterOp Op, object? Value = null)
{
    public static IndexCondition Null(string column) => new(column, IndexFilterOp.IsNull);

    public static IndexCondition NotNull(string column) => new(column, IndexFilterOp.NotNull);

    public static IndexCondition Of(string column, IndexFilterOp op, string value) => new(column, op, value);

    public static IndexCondition Of(string column, IndexFilterOp op, long value) => new(column, op, value);

    public static IndexCondition Of(string column, IndexFilterOp op, bool value) => new(column, op, value);

    public Node ToNode()
    {
        var column = new ColumnRef(Column);
        return Op switch
        {
            IndexFilterOp.IsNull => new IsNull(column),
            IndexFilterOp.NotNull => new IsNotNull(column),
            _ => new Compare(Operator(Op), column, Literal(Value)),
        };
    }

    /// <summary>
    /// The same condition as a predicate other operations take. It is built through the public factories, so a column that is
    /// empty or holds a character no SQL name can carry, an operator that is not one of the eight, or a value that is not text,
    /// a number or a flag is refused here; <see cref="ToNode"/> stays as it is, so an index keeps its identity.
    /// </summary>
    public ColumnPredicate ToPredicate()
    {
        var column = ColumnValue.Column(Column);
        return Op switch
        {
            IndexFilterOp.IsNull => ColumnPredicate.IsNull(column),
            IndexFilterOp.NotNull => ColumnPredicate.IsNotNull(column),
            IndexFilterOp.Equal => ColumnPredicate.Equal(column, Term(Value)),
            IndexFilterOp.NotEqual => ColumnPredicate.NotEqual(column, Term(Value)),
            IndexFilterOp.Less => ColumnPredicate.Less(column, Term(Value)),
            IndexFilterOp.LessOrEqual => ColumnPredicate.LessOrEqual(column, Term(Value)),
            IndexFilterOp.Greater => ColumnPredicate.Greater(column, Term(Value)),
            IndexFilterOp.GreaterOrEqual => ColumnPredicate.GreaterOrEqual(column, Term(Value)),
            _ => throw new ArgumentException("an index condition has no such operator.", nameof(Op)),
        };
    }

    /// <summary>
    /// <see cref="ToPredicate"/> where a predicate is taken. The conversion is not total: a condition that
    /// <see cref="ToPredicate"/> refuses (no column, an undefined operator, a value that is not text, a number or a flag)
    /// throws the same <see cref="ArgumentException"/> here, at the call that takes it.
    /// </summary>
    public static implicit operator ColumnPredicate(IndexCondition condition) => condition.ToPredicate();

    // The identity of the condition in the index-set hash and in an index's shape, where conditions are
    // joined by " and ". It is typed and self-delimiting: the column is escaped (IdentityText), a text
    // value carries its length and is escaped, and a number and a flag carry a tag of their own, so no
    // value can close itself, and the text 'True', the flag true, the text '1' and the number 1 are four
    // identities. A condition reads from the left without its separator.
    public string Identity => Op is IndexFilterOp.IsNull or IndexFilterOp.NotNull
        ? Head
        : Head + Value switch
        {
            string text => ":s:" + Length(text) + ":" + Escaped(text),
            long number => ":i:" + number.ToString(CultureInfo.InvariantCulture),
            bool flag => flag ? ":b:true" : ":b:false",
            _ => ":x:" + Length(Convert.ToString(Value, CultureInfo.InvariantCulture) ?? "") + ":"
                + Escaped(Convert.ToString(Value, CultureInfo.InvariantCulture)),
        };

    private string Head => Escaped(Column) + ":" + Op;

    private static string Length(string text) => text.Length.ToString(CultureInfo.InvariantCulture);

    private static string Escaped(string? part) => IdentityText.Escaped(part, IdentityText.TermStructure);

    private static CompareOp Operator(IndexFilterOp op) => op switch
    {
        IndexFilterOp.Equal => CompareOp.Equal,
        IndexFilterOp.NotEqual => CompareOp.NotEqual,
        IndexFilterOp.Less => CompareOp.Less,
        IndexFilterOp.LessOrEqual => CompareOp.LessOrEqual,
        IndexFilterOp.Greater => CompareOp.Greater,
        _ => CompareOp.GreaterOrEqual,
    };

    private static ColumnValue Term(object? value) => value switch
    {
        string text => ColumnValue.Text(text),
        bool flag => ColumnValue.Bool(flag),
        long number => ColumnValue.Integer(number),
        _ => throw new ArgumentException("an index condition compares with text, a number or a flag.", nameof(Value)),
    };

    private static Node Literal(object? value) => value switch
    {
        string text => new StringLit(text),
        bool flag => new BoolLit(flag),
        long number => new IntLit(number),
        _ => throw new ArgumentException("an index condition compares with text, a number or a flag.", nameof(value)),
    };
}
