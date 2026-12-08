namespace Neemle.OrmLite.Tests.Unit.Migrations;

// ORML-410 (ORML-289 section 803 round 1, LIGHT L2): IndexTerm.Identity feeds OrmSchema.IndexSetHash, which names the
// reconcile migration. Two different terms must never share an identity, so no free-text part (the column, the collation,
// the JSON key) can close itself and read as the next part of the identity.
public sealed class RoundOneJsonIdentityTests
{
    [Fact(DisplayName = "a collated column term cannot forge the identity of a JSON-key term")]
    public void A_collated_column_term_cannot_forge_the_identity_of_a_json_key_term()
    {
        var forged = IndexTerm.Asc("doc").Collate(":json:Text:1:k");
        var json = IndexTerm.JsonKeyOf("doc", "k");

        Assert.NotEqual(json.Identity, forged.Identity);
    }

    [Fact(DisplayName = "no free-text part of a term can forge the structure of the identity: the separators of a part are escaped, and a part without them is written as before")]
    public void Free_text_parts_cannot_close_themselves()
    {
        string[] parts = ["a", "a:b", "a,b", "a|b", "a\\b", "a\\:b", ":json:Text:1:k", "a:plain:asc:Unspecified:"];
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var column in parts)
        {
            Assert.True(seen.Add(IndexTerm.Asc(column).Identity), "column " + column);
            foreach (var part in parts)
            {
                Assert.True(seen.Add(IndexTerm.Asc(column).Collate(part).Identity), "collation " + column + " / " + part);
                Assert.True(seen.Add(IndexTerm.JsonKeyOf(column, part).Identity), "key " + column + " / " + part);
            }
        }
        // The identity of a list of terms is not the identity of one term holding the separator.
        Assert.NotEqual(
            string.Join(",", IndexTerm.Asc("a").Identity, IndexTerm.Asc("b").Identity),
            IndexTerm.Asc("a,b:plain:asc:Unspecified:").Identity);
        Assert.Equal("c:plain:asc:Unspecified:", IndexTerm.Asc("c").Identity);
        Assert.Equal("a\\:b:lowered:desc:First:NO\\,CASE", (IndexTerm.LowerOf("a:b") with { Descending = true }).NullsFirst().Collate("NO,CASE").Identity);
    }

    [Fact(DisplayName = "a bar in a collation cannot forge the filter part of an index shape")]
    public void A_bar_in_a_collation_cannot_forge_the_filter_of_the_shape()
    {
        var collated = new IndexDescriptor("ix", false, false, [IndexTerm.Asc("doc").Collate("x|c Equal 1")], []);
        var filtered = new IndexDescriptor(
            "ix", false, false, [IndexTerm.Asc("doc").Collate("x")], [IndexCondition.Of("c", IndexFilterOp.Equal, "1|")]);

        Assert.NotEqual(filtered.Shape, collated.Shape);
        // Since the filter identity became typed (c:Equal:s:2:1|) the pair no longer collides without the escape, so the
        // golden is what pins it: the bar of the collation is written escaped inside the shape.
        Assert.Equal("|doc:plain:asc:Unspecified:x\\|c Equal 1|", collated.Shape);
    }
}
