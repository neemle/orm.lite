using Xunit;

namespace Neemle.OrmLite.Tests.Unit.SingleTable;

// ORML-297 (ORML-477, leaf B3): a [SingleTable] root's two-part composite key is the composite key of every variant (Architecture
// Decision 9322e1d4 v1, D3, invariants I1 and I5): every variant descriptor names both parts in Order, and a variant's get,
// update and delete match both parts and then its discriminator.
public sealed class RootCompositeKeyFamilyTests
{
    private static readonly FamilyDescriptors Family = FamilyDescriptors.Of("""
        [SingleTable("f", "kind")] public abstract class R
        {
            [Key(Order = 2)] public int No { get; set; }
            [Key(Order = 1)] public Guid Tenant { get; set; }
        }
        [Variant("a")] public sealed class A : R { public string Text { get; set; } = ""; }
        [Variant("b")] public sealed class B : R { public int N { get; set; } }
        """);

    [Fact(DisplayName = "the root and every variant descriptor declare both key parts in Order, whatever the order of the properties (I5)")]
    public void Every_descriptor_declares_the_composite_key()
    {
        foreach (var d in Family.All)
        {
            Assert.True(d.IsCompositeKey);
            Assert.Equal(["Tenant", "No"], d.KeyColumns.Select(c => c.Property));
            Assert.False(d.KeyGenerated);
            Assert.Null(d.Version);
            Assert.DoesNotContain(d.SetColumns, c => c.Key);
        }
        Assert.Equal(["Text"], Family.A.SetColumns.Select(c => c.Property));
    }

    [Theory(DisplayName = "a variant's get by key matches both key parts and then its discriminator (I1)")]
    [InlineData("postgres")]
    [InlineData("sqlite")]
    public void A_variant_get_matches_both_parts_and_the_discriminator(string provider)
    {
        var variant = FamilyDescriptors.Text(EntityStatements.GetByKey(Family.A, [Guid.NewGuid(), 2]), provider);
        var root = FamilyDescriptors.Text(EntityStatements.GetByKey(Family.Root, [Guid.NewGuid(), 2]), provider);

        Assert.EndsWith("WHERE \"tenant\" = @k0 AND \"no\" = @k1 AND \"kind\" = @kind", variant);
        Assert.EndsWith("WHERE \"tenant\" = @k0 AND \"no\" = @k1", root);
    }

    [Theory(DisplayName = "a variant's update matches both key parts and then its discriminator, and sets only its own columns (I1)")]
    [InlineData("postgres")]
    [InlineData("sqlite")]
    public void A_variant_update_matches_both_parts_and_the_discriminator(string provider)
    {
        var sql = FamilyDescriptors.Text(EntityStatements.Update(Family.A, [Guid.NewGuid(), 2, "t", "a"]), provider);

        Assert.Equal("UPDATE \"f\" SET \"text\" = @s0 WHERE \"tenant\" = @key0 AND \"no\" = @key1 AND \"kind\" = @kind", sql);
    }

    [Theory(DisplayName = "a variant's delete by the two key parts matches both and then its discriminator (I1)")]
    [InlineData("postgres")]
    [InlineData("sqlite")]
    public void A_variant_delete_matches_both_parts_and_the_discriminator(string provider)
    {
        var variant = FamilyDescriptors.Text(EntityStatements.DeleteByKey(Family.A, [Guid.NewGuid(), 2]), provider);
        var root = FamilyDescriptors.Text(EntityStatements.DeleteByKey(Family.Root, [Guid.NewGuid(), 2]), provider);

        Assert.Equal("DELETE FROM \"f\" WHERE \"tenant\" = @k0 AND \"no\" = @k1 AND \"kind\" = @kind", variant);
        Assert.Equal("DELETE FROM \"f\" WHERE \"tenant\" = @k0 AND \"no\" = @k1", root);
    }

    [Fact(DisplayName = "a keyed statement of a variant refuses a key of the wrong width before any SQL")]
    public void A_partial_key_is_refused()
    {
        Assert.Throws<ArgumentException>(() => EntityStatements.GetByKey(Family.A, [Guid.NewGuid()]));
        Assert.Throws<ArgumentException>(() => EntityStatements.DeleteByKey(Family.A, [Guid.NewGuid()]));
    }
}
