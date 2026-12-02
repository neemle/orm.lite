using Neemle.OrmLite.Generator;
using Neemle.OrmLite.Tests.Unit.WriteModel;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.SingleTable;

// ORML-297 (ORML-475, leaf B1): a [SingleTable] root's [Version] long is the row version of every variant too (Architecture
// Decision 9322e1d4 v1, D3, invariants I1 and I5). Variants read the root's properties, so each variant descriptor carries
// the same RowVersion, and a variant's update and delete match the key, the discriminator and the version.
public sealed class RootVersionFamilyTests
{
    private static readonly FamilyDescriptors Family = FamilyDescriptors.Of("""
        [SingleTable("f", "kind")] public abstract class R { public Guid Id { get; set; } [Version] public long Rev { get; set; } }
        [Variant("a")] public sealed class A : R { public string Text { get; set; } = ""; }
        [Variant("b")] public sealed class B : R { public int N { get; set; } }
        """);

    [Fact(DisplayName = "the root and every variant descriptor carry the root's RowVersion (I5)")]
    public void Every_descriptor_carries_the_version()
    {
        foreach (var d in Family.All)
        {
            Assert.Equal(("Rev", "rev"), (d.Version!.Property, d.Version.Column));
            Assert.DoesNotContain(d.Version, d.SetColumns);
            Assert.False(d.IsCompositeKey);
            Assert.False(d.KeyGenerated);
        }
        Assert.Equal(["Text"], Family.A.SetColumns.Select(c => c.Property));
        Assert.Equal(["N"], Family.B.SetColumns.Select(c => c.Property));
    }

    [Theory(DisplayName = "a variant's update matches the key, its discriminator and the version, and advances the version (I1)")]
    [InlineData("postgres")]
    [InlineData("sqlite")]
    public void A_variant_update_carries_the_discriminator_and_the_version(string provider)
    {
        var key = Guid.NewGuid();

        var sql = FamilyDescriptors.Text(EntityStatements.Update(Family.A, [key, 4L, "t", "a"]), provider);

        Assert.Equal(
            "UPDATE \"f\" SET \"text\" = @s0, \"rev\" = \"rev\" + 1 WHERE \"id\" = @key AND \"kind\" = @kind AND \"rev\" = @v",
            sql);
    }

    [Theory(DisplayName = "a variant's delete matches the key, its discriminator and the version, in that order (I1)")]
    [InlineData("postgres")]
    [InlineData("sqlite")]
    public void A_variant_delete_carries_the_discriminator_and_the_version(string provider)
    {
        var sql = FamilyDescriptors.Text(EntityStatements.DeleteByKey(Family.A, [Guid.NewGuid()], 4L), provider);

        Assert.Equal("DELETE FROM \"f\" WHERE \"id\" = @k AND \"kind\" = @kind AND \"rev\" = @v", sql);
    }

    [Fact(DisplayName = "a variant's get matches the key and its discriminator, and the root's get only the key (I1)")]
    public void A_variant_get_carries_the_discriminator()
    {
        var variant = FamilyDescriptors.Text(EntityStatements.Get(Family.A, Guid.NewGuid()), "postgres");
        var root = FamilyDescriptors.Text(EntityStatements.Get(Family.Root, Guid.NewGuid()), "postgres");

        Assert.EndsWith("WHERE \"id\" = @k AND \"kind\" = @kind", variant);
        Assert.EndsWith("WHERE \"id\" = @k", root);
    }

    [Fact(DisplayName = "the root's update matches the instance's own kind, and the version, so it reclassifies no row (I1)")]
    public void The_root_update_filters_on_the_instance_kind()
    {
        var sql = FamilyDescriptors.Text(EntityStatements.Update(Family.Root, [Guid.NewGuid(), 4L, "t", null, "a"]), "postgres");

        Assert.EndsWith("WHERE \"id\" = @key AND \"kind\" = @kind AND \"rev\" = @v", sql);
        Assert.Equal(["Text", "N"], Family.Root.SetColumns.Select(c => c.Property));
    }

    [Fact(DisplayName = "a new row of any variant starts at version 1, whatever the entity carried")]
    public void A_variant_insert_starts_at_version_one()
    {
        var statement = FamilyDescriptors.Compile(EntityStatements.Insert(Family.A, [Guid.NewGuid(), 9L, "t", "a"]), "postgres");

        Assert.Contains(1L, statement.Parameters.Select(p => p.Value));
        Assert.DoesNotContain(9L, statement.Parameters.Select(p => p.Value));
    }

    [Theory(DisplayName = "a graph save of a versioned family's root or variant is still ORMLITE043, naming the inherited [Version] (AC6)")]
    [InlineData("R")]
    [InlineData("A")]
    public void A_graph_save_of_a_versioned_family_is_refused(string type)
    {
        var error = Assert.Single(Generate.Analyze(new GraphSaveWriteModelAnalyzer(), """
            [SingleTable("f", "kind")] public abstract class R { public Guid Id { get; set; } [Version] public long Rev { get; set; } }
            [Variant("a")] public sealed class A : R { public string Text { get; set; } = ""; }
            public static class Calls
            {
                public static System.Threading.Tasks.Task<GraphSaveResult> Save(OrmContext db, GraphSaveRequest<
            """ + type + "> request) => GraphSave.SaveAsync(db, request);\n}"));

        Assert.Equal("ORMLITE043", error.Id);
        Assert.Contains("'Rev' is [Version]", error.GetMessage());
    }
}
