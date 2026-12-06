using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// ORML-435 (F3): the empty collation (a non-null, empty string) is a different term from a term without a collation
// (record equality says so), so it must have a different identity too. It is written as a backslash and a zero, a
// string the escape never produces: the escape writes a backslash only in front of a backslash or a structural
// character. The identity of every other term, a null collation included, is unchanged.
public sealed class EmptyCollationIdentityTests
{
    private static string Hash(IndexTerm term) =>
        OrmSchema.Of("Tok", EntityDescriptor.Of("Gold.T", "t", true).Index("ix", false, false, [term])).IndexSetHash;

    [Fact(DisplayName = "Collate empty has an identity of its own, and so has the generator's IndexTerm.Of with empty")]
    public void The_empty_collation_is_not_no_collation()
    {
        var empty = IndexTerm.Asc("c").Collate("");
        var generated = IndexTerm.Of("c", false, NullsPlacement.Unspecified, "", false);

        Assert.NotEqual(IndexTerm.Asc("c"), empty);
        Assert.NotEqual(IndexTerm.Asc("c").Identity, empty.Identity);
        Assert.Equal(empty.Identity, generated.Identity);
        Assert.NotEqual(IndexTerm.Asc("c").Identity, generated.Identity);
    }

    [Fact(DisplayName = "the empty collation changes the shape of an index and the hash of the index set")]
    public void The_empty_collation_reaches_the_shape_and_the_hash()
    {
        var none = new IndexDescriptor("ix", false, false, [IndexTerm.Asc("c")], []);
        var empty = new IndexDescriptor("ix", false, false, [IndexTerm.Asc("c").Collate("")], []);

        Assert.NotEqual(none.Shape, empty.Shape);
        Assert.NotEqual(Hash(IndexTerm.Asc("c")), Hash(IndexTerm.Asc("c").Collate("")));
        Assert.NotEqual(Hash(IndexTerm.Desc("c")), Hash(IndexTerm.Desc("c").Collate("")));
        Assert.NotEqual(Hash(IndexTerm.LowerOf("c")), Hash(IndexTerm.LowerOf("c").Collate("")));
    }

    [Fact(DisplayName = "the marker of the empty collation is written by no collation text, escaped or not")]
    public void No_collation_text_forges_the_marker()
    {
        string[] collations =
            ["\\0", "0", "\\", "\\\\", "\\\\0", ":", "\\:", "x", "C", "C:0", "\\0:", "\\,", "\\|", " "];
        var seen = new HashSet<string>(StringComparer.Ordinal)
        {
            IndexTerm.Asc("c").Identity,
            IndexTerm.Asc("c").Collate("").Identity,
        };

        Assert.Equal(2, seen.Count);
        foreach (var collation in collations)
            Assert.True(seen.Add(IndexTerm.Asc("c").Collate(collation).Identity), collation);

        Assert.Equal(2 + collations.Length, seen.Count);
    }

    [Fact(DisplayName = "the identity texts of the empty, a missing and a named collation are pinned")]
    public void The_identity_texts_are_pinned()
    {
        Assert.Equal("c:plain:asc:Unspecified:\\0", IndexTerm.Asc("c").Collate("").Identity);
        Assert.Equal("c:plain:asc:Unspecified:", IndexTerm.Asc("c").Identity);
        Assert.Equal("c:plain:asc:Unspecified:C", IndexTerm.Asc("c").Collate("C").Identity);
        Assert.Equal(
            "c:lowered:desc:First:\\0", new IndexTerm("c", true, NullsPlacement.First, "", true).Identity);
    }
}
