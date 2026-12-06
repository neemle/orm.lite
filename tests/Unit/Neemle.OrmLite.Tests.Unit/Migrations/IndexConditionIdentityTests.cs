namespace Neemle.OrmLite.Tests.Unit.Migrations;

// ORML-353 (D3): the identity text of an index condition is typed and self-delimiting, and it feeds the index shape and
// the index-set hash that names the reconcile migration. The text is pinned for every kind of value, because the format
// is the contract: a column and an operator, then for a text its length and its escaped contents, for a number and a
// flag a tag of their own. The characters that carry the structure (backslash, colon, comma, bar) are escaped.
public sealed class IndexConditionIdentityTests
{
    [Fact(DisplayName = "a null test and a not-null test carry the column and the operator only")]
    public void A_null_test_has_no_value_part()
    {
        Assert.Equal("c:IsNull", IndexCondition.Null("c").Identity);
        Assert.Equal("c:NotNull", IndexCondition.NotNull("c").Identity);
        Assert.Equal("a\\:b:IsNull", IndexCondition.Null("a:b").Identity);
    }

    [Theory(DisplayName = "a text value is written with its length and its escaped contents")]
    [InlineData("", "c:Equal:s:0:")]
    [InlineData("ab", "c:Equal:s:2:ab")]
    [InlineData("True", "c:Equal:s:4:True")]
    [InlineData("1", "c:Equal:s:1:1")]
    [InlineData("a and status Equal b", "c:Equal:s:20:a and status Equal b")]
    [InlineData("5:abcde", "c:Equal:s:7:5\\:abcde")]
    [InlineData("a:b,c|d\\e", "c:Equal:s:9:a\\:b\\,c\\|d\\\\e")]
    public void A_text_value_is_counted_and_escaped(string value, string identity) =>
        Assert.Equal(identity, IndexCondition.Of("c", IndexFilterOp.Equal, value).Identity);

    [Fact(DisplayName = "a number and a flag carry a tag of their own, in invariant form")]
    public void A_number_and_a_flag_have_their_own_tag()
    {
        Assert.Equal("c:Less:i:5", IndexCondition.Of("c", IndexFilterOp.Less, 5L).Identity);
        Assert.Equal("c:Greater:i:-5", IndexCondition.Of("c", IndexFilterOp.Greater, -5L).Identity);
        Assert.Equal(
            "c:Equal:i:9223372036854775807", IndexCondition.Of("c", IndexFilterOp.Equal, long.MaxValue).Identity);
        Assert.Equal("c:Equal:b:true", IndexCondition.Of("c", IndexFilterOp.Equal, true).Identity);
        Assert.Equal("c:NotEqual:b:false", IndexCondition.Of("c", IndexFilterOp.NotEqual, false).Identity);
    }

    [Fact(DisplayName = "a value of no supported kind has an identity of its own, which no supported kind can write")]
    public void An_unsupported_value_has_its_own_tag()
    {
        Assert.Equal("c:Equal:x:1:5", new IndexCondition("c", IndexFilterOp.Equal, 5).Identity);
        Assert.Equal("c:Equal:x:0:", new IndexCondition("c", IndexFilterOp.Equal).Identity);
        Assert.NotEqual(
            new IndexCondition("c", IndexFilterOp.Equal, 5).Identity,
            IndexCondition.Of("c", IndexFilterOp.Equal, 5L).Identity);
    }

    [Fact(DisplayName = "the text True, the flag true, the text 1 and the number 1 are four identities")]
    public void A_flag_and_a_number_are_not_their_text()
    {
        string[] identities =
        [
            IndexCondition.Of("c", IndexFilterOp.Equal, "True").Identity,
            IndexCondition.Of("c", IndexFilterOp.Equal, true).Identity,
            IndexCondition.Of("c", IndexFilterOp.Equal, "1").Identity,
            IndexCondition.Of("c", IndexFilterOp.Equal, 1L).Identity,
        ];

        Assert.Equal(4, identities.Distinct(StringComparer.Ordinal).Count());
    }

    [Fact(DisplayName = "an index with no filter writes no filter part, so a set without a filter keeps its hash")]
    public void An_empty_filter_writes_nothing()
    {
        var plain = new IndexDescriptor("ix", false, false, [IndexTerm.Asc("a").Collate("NOCASE")], []);

        Assert.Equal("|a:plain:asc:Unspecified:NOCASE|", plain.Shape);
        Assert.Equal("", new IndexDescriptor("ix", false, false, [IndexTerm.Asc("a")], []).Shape);
    }
}
