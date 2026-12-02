using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Integration.ColumnExpressions;

// ORML-280 I4 on the Integration tier: the value semantics of the two builders and the conversion of an IndexCondition,
// so that the tier covers the members of the types on its own (the same cases as the Unit tier, in fewer words).
public sealed class ColumnExpressionValueTests
{
    private static readonly ColumnValue A = ColumnValue.Column("a");
    private static readonly ColumnValue One = ColumnValue.Integer(1);

    [Fact(DisplayName = "ORML-280 AC1 every term kind builds and equals its twin, and differs from another term")]
    public void Terms_are_values()
    {
        ColumnValue[] terms =
        [
            A, ColumnValue.Text("x"), One, ColumnValue.Decimal(1.5m), ColumnValue.Bool(true), ColumnValue.Uuid(Guid.Empty),
            ColumnValue.Timestamp(new DateTime(2024, 1, 2, 3, 4, 5, DateTimeKind.Utc)),
            ColumnValue.Timestamp(new DateTimeOffset(2024, 1, 2, 3, 4, 6, TimeSpan.Zero)),
            ColumnValue.NullLiteral(), ColumnValue.Now(), ColumnValue.Lower(A), ColumnValue.Length(A),
            ColumnValue.Coalesce(A, One), ColumnValue.JsonKeyValue("doc", new JsonKey("k")),
            ColumnValue.JsonKeyValue("doc", new JsonKey("k"), JsonValueOrder.Number),
        ];

        for (var i = 0; i < terms.Length; i++)
        {
            Assert.True(terms[i].Equals(terms[i]));
            Assert.True(terms[i].Equals((object)terms[i]));
            Assert.Equal(terms[i].GetHashCode(), terms[i].GetHashCode());
            Assert.Equal(terms[i].ToNode().ToString(), terms[i].ToString());
            Assert.False(terms[i].Equals((ColumnValue?)null));
            Assert.False(terms[i].Equals("x"));
            for (var j = i + 1; j < terms.Length; j++) Assert.False(terms[i].Equals(terms[j]), i + " and " + j);
        }
    }

    [Fact(DisplayName = "ORML-280 AC1 every predicate kind builds, folds from the left and equals its twin")]
    public void Predicates_are_values()
    {
        var p = ColumnPredicate.Equal(A, One);
        var q = ColumnPredicate.IsNull(A);
        ColumnPredicate[] all =
        [
            p, ColumnPredicate.NotEqual(A, One), ColumnPredicate.Less(A, One), ColumnPredicate.LessOrEqual(A, One),
            ColumnPredicate.Greater(A, One), ColumnPredicate.GreaterOrEqual(A, One), q, ColumnPredicate.IsNotNull(A),
            ColumnPredicate.In(A, One, ColumnValue.Integer(2)), p & q, p | q, !p, ColumnPredicate.Always(),
            ColumnPredicate.And(p, q, p), ColumnPredicate.Or(p, q, p),
        ];

        for (var i = 0; i < all.Length; i++)
        {
            Assert.True(all[i].Equals(all[i]));
            Assert.True(all[i].Equals((object)all[i]));
            Assert.Equal(all[i].GetHashCode(), all[i].GetHashCode());
            Assert.Equal(all[i].ToNode().ToString(), all[i].ToString());
            Assert.False(all[i].Equals((ColumnPredicate?)null));
            Assert.False(all[i].Equals("x"));
            for (var j = i + 1; j < all.Length; j++) Assert.False(all[i].Equals(all[j]), i + " and " + j);
        }

        Assert.Same(p, ColumnPredicate.And(p));
        Assert.Same(p, ColumnPredicate.Or(p));
        Assert.Equal(new And(new And(p.ToNode(), q.ToNode()), p.ToNode()), ColumnPredicate.And(p, q, p).ToNode());
        Assert.Equal(new Or(new Or(p.ToNode(), q.ToNode()), p.ToNode()), ColumnPredicate.Or(p, q, p).ToNode());
    }

    [Fact(DisplayName = "ORML-280 AC4 an IndexCondition converts to the predicate whose node is its own, for every operator and value kind")]
    public void Conditions_convert()
    {
        IndexFilterOp[] comparing =
        [
            IndexFilterOp.Equal, IndexFilterOp.NotEqual, IndexFilterOp.Less, IndexFilterOp.LessOrEqual, IndexFilterOp.Greater,
            IndexFilterOp.GreaterOrEqual,
        ];
        foreach (var op in comparing)
            foreach (var condition in new[] { IndexCondition.Of("c", op, "t"), IndexCondition.Of("c", op, 3L), IndexCondition.Of("c", op, true) })
            {
                Assert.Equal(condition.ToNode(), condition.ToPredicate().ToNode());
                ColumnPredicate implicitly = condition;
                Assert.Equal(condition.ToNode(), implicitly.ToNode());
            }

        Assert.Equal(IndexCondition.Null("c").ToNode(), IndexCondition.Null("c").ToPredicate().ToNode());
        Assert.Equal(IndexCondition.NotNull("c").ToNode(), IndexCondition.NotNull("c").ToPredicate().ToNode());
        Assert.Throws<ArgumentException>(() => new IndexCondition("c", (IndexFilterOp)99, 1L).ToPredicate());
        Assert.Throws<ArgumentException>(() => new IndexCondition("c", IndexFilterOp.Equal, 1.5).ToPredicate());
        Assert.ThrowsAny<ArgumentException>(() => IndexCondition.NotNull("").ToPredicate());
    }
}
