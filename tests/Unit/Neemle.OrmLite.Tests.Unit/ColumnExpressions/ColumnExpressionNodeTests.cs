using System.Globalization;
using System.Reflection;
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Unit.ColumnExpressions;

// ORML-280 U1 and U8 on the Unit tier: every term and predicate of the builders stands for exactly the tree it is meant
// to (record equality), the types are values (Equals, GetHashCode, ToString), and the one new leaf behaves as a node.
public sealed class ColumnExpressionNodeTests
{
    private static readonly Guid Id = Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e");

    private static ColumnRef Col(string name) => new(name);

    private static Call Fn1(Fn function, params Node[] arguments) => new(function, NodeList.Of(arguments));

    public static TheoryData<string, ColumnValue, Node> Values() => new()
    {
        { "a column", ColumnValue.Column("a"), Col("a") },
        { "a column named with a quote", ColumnValue.Column("it's \"a\""), Col("it's \"a\"") },
        { "text", ColumnValue.Text("x"), new StringLit("x") },
        { "empty text", ColumnValue.Text(""), new StringLit("") },
        { "an integer", ColumnValue.Integer(-5), new IntLit(-5) },
        { "a decimal", ColumnValue.Decimal(9.50m), new DecimalLit(9.50m) },
        { "true", ColumnValue.Bool(true), new BoolLit(true) },
        { "false", ColumnValue.Bool(false), new BoolLit(false) },
        { "a uuid", ColumnValue.Uuid(Id), new StringLit("0f8fad5b-d9cb-469f-a165-70867728950e") },
        { "a utc moment", ColumnValue.Timestamp(new DateTime(2024, 5, 6, 7, 8, 9, 123, DateTimeKind.Utc)), new StringLit("2024-05-06T07:08:09.1230000Z") },
        { "an unspecified moment is kept as written", ColumnValue.Timestamp(new DateTime(2024, 5, 6, 7, 8, 9, DateTimeKind.Unspecified)), new StringLit("2024-05-06T07:08:09.0000000Z") },
        { "a local moment goes through UTC", ColumnValue.Timestamp(Local), new StringLit(Local.ToUniversalTime().ToString(ParamLiterals.MomentFormat, CultureInfo.InvariantCulture)) },
        { "an offset moment goes through UTC", ColumnValue.Timestamp(new DateTimeOffset(2024, 5, 6, 9, 8, 9, TimeSpan.FromHours(2))), new StringLit("2024-05-06T07:08:09.0000000Z") },
        { "the null literal", ColumnValue.NullLiteral(), new NullLit() },
        { "now", ColumnValue.Now(), new ClockNow() },
        { "lower", ColumnValue.Lower(ColumnValue.Column("a")), Fn1(Fn.Lower, Col("a")) },
        { "length", ColumnValue.Length(ColumnValue.Column("a")), Fn1(Fn.Length, Col("a")) },
        { "coalesce of two", ColumnValue.Coalesce(ColumnValue.Column("a"), ColumnValue.Text("")), Fn1(Fn.Coalesce, Col("a"), new StringLit("")) },
        { "coalesce of three", ColumnValue.Coalesce(ColumnValue.Column("a"), ColumnValue.Column("b"), ColumnValue.Integer(0)), Fn1(Fn.Coalesce, Col("a"), Col("b"), new IntLit(0)) },
        { "a key read, in text order by default", ColumnValue.JsonKeyValue("doc", new JsonKey("k")), JsonKey("doc", "k", JsonValueOrder.Text) },
        { "a key read in number order", ColumnValue.JsonKeyValue("doc", new JsonKey("k"), JsonValueOrder.Number), JsonKey("doc", "k", JsonValueOrder.Number) },
        { "a key read in boolean order", ColumnValue.JsonKeyValue("doc", new JsonKey("k"), JsonValueOrder.Boolean), JsonKey("doc", "k", JsonValueOrder.Boolean) },
        { "an empty key is a key", ColumnValue.JsonKeyValue("doc", new JsonKey("")), JsonKey("doc", "", JsonValueOrder.Text) },
        { "a function of a function", ColumnValue.Lower(ColumnValue.Coalesce(ColumnValue.Column("a"), ColumnValue.Text("x"))), Fn1(Fn.Lower, Fn1(Fn.Coalesce, Col("a"), new StringLit("x"))) },
    };

    private static readonly DateTime Local = new(2024, 5, 6, 7, 8, 9, DateTimeKind.Local);

    private static Comparable JsonKey(string column, string key, JsonValueOrder order) =>
        new(new JsonKeyText(Col(column), new StringLit(key)), order);

    [Theory(DisplayName = "ORML-280 AC1 AC2 each value term builds the one tree it stands for, over existing nodes and a name never bare")]
    [MemberData(nameof(Values))]
    public void A_value_term_is_its_tree(string what, ColumnValue term, Node expected)
    {
        Assert.Equal(expected, term.ToNode());
        Assert.True(what.Length > 0);
    }

    private static readonly ColumnValue A = ColumnValue.Column("a");
    private static readonly ColumnValue B = ColumnValue.Column("b");
    private static readonly ColumnValue One = ColumnValue.Integer(1);

    public static TheoryData<string, ColumnPredicate, Node> Predicates() => new()
    {
        { "equal", ColumnPredicate.Equal(A, One), new Compare(CompareOp.Equal, Col("a"), new IntLit(1)) },
        { "not equal", ColumnPredicate.NotEqual(A, One), new Compare(CompareOp.NotEqual, Col("a"), new IntLit(1)) },
        { "less", ColumnPredicate.Less(A, One), new Compare(CompareOp.Less, Col("a"), new IntLit(1)) },
        { "less or equal", ColumnPredicate.LessOrEqual(A, One), new Compare(CompareOp.LessOrEqual, Col("a"), new IntLit(1)) },
        { "greater", ColumnPredicate.Greater(A, One), new Compare(CompareOp.Greater, Col("a"), new IntLit(1)) },
        { "greater or equal", ColumnPredicate.GreaterOrEqual(A, One), new Compare(CompareOp.GreaterOrEqual, Col("a"), new IntLit(1)) },
        { "column against column", ColumnPredicate.Less(A, B), new Compare(CompareOp.Less, Col("a"), Col("b")) },
        { "literal against column", ColumnPredicate.Equal(One, A), new Compare(CompareOp.Equal, new IntLit(1), Col("a")) },
        { "term against term", ColumnPredicate.Equal(ColumnValue.Lower(A), ColumnValue.Text("x")), new Compare(CompareOp.Equal, Fn1(Fn.Lower, Col("a")), new StringLit("x")) },
        { "is null", ColumnPredicate.IsNull(A), new IsNull(Col("a")) },
        { "is not null", ColumnPredicate.IsNotNull(A), new IsNotNull(Col("a")) },
        { "is null of the null literal is allowed", ColumnPredicate.IsNull(ColumnValue.NullLiteral()), new IsNull(new NullLit()) },
        { "in one item", ColumnPredicate.In(A, One), new InList(Col("a"), NodeList.Of([new IntLit(1)])) },
        { "in several items", ColumnPredicate.In(A, One, B, ColumnValue.Text("x")), new InList(Col("a"), NodeList.Of([new IntLit(1), Col("b"), new StringLit("x")])) },
        { "in of an expression", ColumnPredicate.In(ColumnValue.Lower(A), ColumnValue.Text("x")), new InList(Fn1(Fn.Lower, Col("a")), NodeList.Of([new StringLit("x")])) },
        { "and of two", ColumnPredicate.And(P(1), P(2)), new And(Cmp(1), Cmp(2)) },
        { "and of three folds from the left", ColumnPredicate.And(P(1), P(2), P(3)), new And(new And(Cmp(1), Cmp(2)), Cmp(3)) },
        { "and of four folds from the left", ColumnPredicate.And(P(1), P(2), P(3), P(4)), new And(new And(new And(Cmp(1), Cmp(2)), Cmp(3)), Cmp(4)) },
        { "or of two", ColumnPredicate.Or(P(1), P(2)), new Or(Cmp(1), Cmp(2)) },
        { "or of three folds from the left", ColumnPredicate.Or(P(1), P(2), P(3)), new Or(new Or(Cmp(1), Cmp(2)), Cmp(3)) },
        { "and of one is that operand", ColumnPredicate.And(P(1)), Cmp(1) },
        { "or of one is that operand", ColumnPredicate.Or(P(1)), Cmp(1) },
        { "not", ColumnPredicate.Not(P(1)), new Not(Cmp(1)) },
        { "the and operator", P(1) & P(2), new And(Cmp(1), Cmp(2)) },
        { "the or operator", P(1) | P(2), new Or(Cmp(1), Cmp(2)) },
        { "the not operator", !P(1), new Not(Cmp(1)) },
        { "operators nest as written", (P(1) | P(2)) & !P(3), new And(new Or(Cmp(1), Cmp(2)), new Not(Cmp(3))) },
        { "always", ColumnPredicate.Always(), new BoolLit(true) },
    };

    private static ColumnPredicate P(long n) => ColumnPredicate.Equal(A, ColumnValue.Integer(n));

    private static Compare Cmp(long n) => new(CompareOp.Equal, Col("a"), new IntLit(n));

    [Theory(DisplayName = "ORML-280 AC1 AC2 each predicate builds the one tree it stands for, And and Or folding from the left")]
    [MemberData(nameof(Predicates))]
    public void A_predicate_is_its_tree(string what, ColumnPredicate predicate, Node expected)
    {
        Assert.Equal(expected, predicate.ToNode());
        Assert.True(what.Length > 0);
    }

    [Fact(DisplayName = "ORML-280 AC1 a single operand is returned as it is, not rebuilt")]
    public void A_single_operand_is_the_operand()
    {
        var only = P(1);

        Assert.Same(only, ColumnPredicate.And(only));
        Assert.Same(only, ColumnPredicate.Or(only));
    }

    [Fact(DisplayName = "ORML-280 AC2 a value term and a predicate are equal when their trees are, and differ when they differ")]
    public void Terms_and_predicates_are_values()
    {
        Assert.True(A.Equals(ColumnValue.Column("a")));
        Assert.True(A.Equals((object)ColumnValue.Column("a")));
        Assert.Equal(A.GetHashCode(), ColumnValue.Column("a").GetHashCode());
        Assert.False(A.Equals(B));
        Assert.False(A.Equals((ColumnValue?)null));
        Assert.False(A.Equals("a"));
        Assert.Equal(A.ToNode().ToString(), A.ToString());

        Assert.True(P(1).Equals(P(1)));
        Assert.True(P(1).Equals((object)P(1)));
        Assert.Equal(P(1).GetHashCode(), P(1).GetHashCode());
        Assert.False(P(1).Equals(P(2)));
        Assert.False(P(1).Equals((ColumnPredicate?)null));
        Assert.False(P(1).Equals("a"));
        Assert.Equal(P(1).ToNode().ToString(), P(1).ToString());
    }

    [Fact(DisplayName = "ORML-280 AC2 decimal literals that differ only in scale are one tree (record equality), and their text keeps the scale")]
    public void Decimal_equality_ignores_scale()
    {
        Assert.Equal(new DecimalLit(1.0m), new DecimalLit(1.00m));
        Assert.Equal("1.00", Sqlite.SqliteProvider.Instance.CreateSerializer().Fragment(new DecimalLit(1.00m)).Trim('\''));
    }

    // U8: the one new leaf is a node like the others.
    [Fact(DisplayName = "ORML-280 AC2 DecimalLit requires exact decimals, has no children and no text member")]
    public void DecimalLit_is_a_data_leaf()
    {
        var node = new DecimalLit(1.5m);

        Assert.Equal([Capability.ExactDecimal], node.Requires());
        Assert.Empty(node.Children());
        Assert.DoesNotContain(typeof(DecimalLit).GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly).Select(p => p.PropertyType), t => t == typeof(string) || t == typeof(char));
    }

    [Fact(DisplayName = "ORML-280 AC2 DecimalLit.Accept dispatches to the Visit overload of its own type")]
    public void DecimalLit_accepts_its_visitor()
    {
        var recorder = DispatchProxy.Create<INodeVisitor, Recorder>();
        new DecimalLit(2m).Accept(recorder);

        Assert.Equal(["DecimalLit"], ((Recorder)(object)recorder).Seen);
    }

    public class Recorder : DispatchProxy
    {
        public List<string> Seen { get; } = [];

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            Seen.Add(args![0]!.GetType().Name);
            return null;
        }
    }

    [Fact(DisplayName = "ORML-280 AC2 Fn.Length is the last member of Fn, so no number moved")]
    public void Length_is_appended()
    {
        var members = Enum.GetValues<Fn>();

        Assert.Equal(Fn.Length, members[^1]);
        Assert.Equal((int)Fn.Max + 1, (int)Fn.Length);
    }
}
