using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;

namespace Neemle.OrmLite.Tests.Unit.ColumnExpressions;

// ORML-280 AC4 U4 on the Unit tier: an IndexCondition is a predicate. Its node stays what it was (so an index keeps its
// identity), and the predicate it converts to is built through the public factories, so it is that node for all eight
// operators and the three value kinds, and a condition the node would have written wrongly is refused by the conversion.
public sealed class IndexConditionPredicateTests
{
    private static readonly IndexFilterOp[] Comparing =
    [
        IndexFilterOp.Equal, IndexFilterOp.NotEqual, IndexFilterOp.Less, IndexFilterOp.LessOrEqual,
        IndexFilterOp.Greater, IndexFilterOp.GreaterOrEqual,
    ];

    public static TheoryData<IndexFilterOp, string> Operators()
    {
        var data = new TheoryData<IndexFilterOp, string>();
        foreach (var op in Comparing)
            foreach (var kind in new[] { "text", "number", "flag" })
                data.Add(op, kind);
        return data;
    }

    private static IndexCondition Condition(IndexFilterOp op, string kind) => kind switch
    {
        "text" => IndexCondition.Of("c", op, "it's"),
        "number" => IndexCondition.Of("c", op, -3L),
        _ => IndexCondition.Of("c", op, true),
    };

    [Theory(DisplayName = "ORML-280 AC4 the six comparing operators over text, a number and a flag convert to the predicate whose node is the condition's node")]
    [MemberData(nameof(Operators))]
    public void A_comparison_converts(IndexFilterOp op, string kind)
    {
        var condition = Condition(op, kind);

        Assert.Equal(condition.ToNode(), condition.ToPredicate().ToNode());
        Assert.Equal(condition.ToNode(), ((ColumnPredicate)condition).ToNode());
    }

    [Fact(DisplayName = "ORML-280 AC4 IsNull and NotNull convert to IsNull and IsNotNull, whatever value the condition carries")]
    public void A_null_test_converts()
    {
        Assert.Equal(IndexCondition.Null("c").ToNode(), IndexCondition.Null("c").ToPredicate().ToNode());
        Assert.Equal(IndexCondition.NotNull("c").ToNode(), IndexCondition.NotNull("c").ToPredicate().ToNode());
        Assert.Equal(new IndexCondition("c", IndexFilterOp.IsNull, 5.5).ToNode(), new IndexCondition("c", IndexFilterOp.IsNull, 5.5).ToPredicate().ToNode());
        Assert.Equal(ColumnPredicate.IsNull(ColumnValue.Column("c")), IndexCondition.Null("c").ToPredicate());
    }

    [Fact(DisplayName = "ORML-280 AC4 the conversion is implicit, so a condition stands where a predicate is taken and combines with one")]
    public void The_conversion_is_implicit()
    {
        ColumnPredicate taken = IndexCondition.Of("c", IndexFilterOp.Equal, 1L);
        var combined = IndexCondition.Null("d") & ColumnPredicate.IsNotNull(ColumnValue.Column("e"));

        Assert.Equal(ColumnPredicate.Equal(ColumnValue.Column("c"), ColumnValue.Integer(1)), taken);
        Assert.Equal(new And(IndexCondition.Null("d").ToNode(), new IsNotNull(new ColumnRef("e"))), combined.ToNode());
    }

    [Fact(DisplayName = "ORML-280 AC4 a condition with no column, an undefined operator or a value that is not text, a number or a flag is refused by the conversion")]
    public void An_invalid_condition_is_refused()
    {
        Assert.IsType<ArgumentNullException>(Assert.ThrowsAny<ArgumentException>(() => default(IndexCondition).ToPredicate()));
        Assert.Equal("name", Assert.ThrowsAny<ArgumentException>(() => IndexCondition.Null("").ToPredicate()).ParamName);
        Assert.Equal("Op", Assert.Throws<ArgumentException>(() => new IndexCondition("c", (IndexFilterOp)99, 1L).ToPredicate()).ParamName);
        Assert.Equal("Value", Assert.Throws<ArgumentException>(() => new IndexCondition("c", IndexFilterOp.Equal, 5).ToPredicate()).ParamName);
        Assert.Equal("Value", Assert.Throws<ArgumentException>(() => new IndexCondition("c", IndexFilterOp.Less, null).ToPredicate()).ParamName);
        Assert.Equal("value", Assert.Throws<ArgumentException>(() => IndexCondition.Of("c", IndexFilterOp.Equal, "a\0b").ToPredicate()).ParamName);
    }

    [Fact(DisplayName = "ORML-280 AC4 ToNode is unchanged: an undefined operator is still written as the last comparison there, only the conversion refuses it")]
    public void ToNode_is_unchanged()
    {
        Assert.Equal(new Compare(CompareOp.GreaterOrEqual, new ColumnRef("c"), new IntLit(1)), new IndexCondition("c", (IndexFilterOp)99, 1L).ToNode());
    }

    [Fact(DisplayName = "ORML-280 AC4 a CreateIndex that takes the converted predicate is the CreateIndex the condition makes")]
    public void An_index_takes_either()
    {
        var condition = IndexCondition.Of("status", IndexFilterOp.Equal, "open");
        var terms = NodeList.Of([new ColumnRef("rank")]);

        var fromCondition = new CreateIndex("ix", "t", terms, true, new Where(NodeList.Of([condition.ToNode()])));
        var fromPredicate = new CreateIndex("ix", "t", terms, true, new Where(NodeList.Of([((ColumnPredicate)condition).ToNode()])));

        Assert.Equal(fromCondition, fromPredicate);
        Assert.Equal(
            DdlCompiler.Render([fromCondition], PostgresProvider.Instance),
            DdlCompiler.Render([fromPredicate], PostgresProvider.Instance));
    }
}
