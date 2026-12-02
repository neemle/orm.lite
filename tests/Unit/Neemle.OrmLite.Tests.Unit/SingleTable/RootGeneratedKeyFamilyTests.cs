using Neemle.OrmLite.Generator;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Tests.Unit.WriteModel;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.SingleTable;

// ORML-297 (ORML-476, leaf B2): a [SingleTable] root's [Key, DatabaseGenerated] int or long key is the generated key of every
// variant (Architecture Decision 9322e1d4 v1, D3, invariants I1, I4 and I5): each variant descriptor declares it, a variant's
// insert leaves it out, still writes the discriminator and returns the key, and its get, update and delete match the key and
// the discriminator.
public sealed class RootGeneratedKeyFamilyTests
{
    private static string Source(string type) => "[SingleTable(\"f\", \"kind\")] public abstract class R { [Key, DatabaseGenerated] public "
        + type + " Id { get; set; } } [Variant(\"a\")] public sealed class A : R { public string Text { get; set; } = \"\"; } "
        + "[Variant(\"b\")] public sealed class B : R { public int N { get; set; } }";

    [Theory(DisplayName = "the root and every variant descriptor declare the generated key, and no column of theirs is an assignment target of the key (I5)")]
    [InlineData("int", ColumnType.Int32)]
    [InlineData("long", ColumnType.Int64)]
    public void Every_descriptor_declares_the_generated_key(string type, ColumnType column)
    {
        var family = FamilyDescriptors.Of(Source(type));

        foreach (var d in family.All)
        {
            Assert.True(d.KeyGenerated);
            Assert.Equal((("Id", "id"), column), ((d.SoleKey!.Property, d.SoleKey.Column), d.SoleKey.Type));
            Assert.Null(d.Version);
            Assert.DoesNotContain(d.SoleKey, d.SetColumns);
        }
        Assert.Equal(["Text"], family.A.SetColumns.Select(c => c.Property));
    }

    [Theory(DisplayName = "a variant's insert leaves the generated key out, writes its discriminator and returns the key, on both providers (I4)")]
    [InlineData("int", "postgres")]
    [InlineData("long", "postgres")]
    [InlineData("int", "sqlite")]
    [InlineData("long", "sqlite")]
    public void A_variant_insert_returns_the_key_and_writes_the_discriminator(string type, string provider)
    {
        var family = FamilyDescriptors.Of(Source(type));

        var variant = FamilyDescriptors.Compile(EntityStatements.Insert(family.A, [0L, "t", "a"]), provider);
        var root = FamilyDescriptors.Compile(EntityStatements.Insert(family.Root, [0L, "t", null, "a"]), provider);

        Assert.Equal("INSERT INTO \"f\" (\"text\", \"kind\") VALUES (@p0, @p1) RETURNING \"id\"", variant.Text);
        Assert.Equal(["t", "a"], variant.Parameters.Select(p => p.Value));
        Assert.Equal("INSERT INTO \"f\" (\"text\", \"n\", \"kind\") VALUES (@p0, @p1, @p2) RETURNING \"id\"", root.Text);
        Assert.Equal(["t", null, "a"], root.Parameters.Select(p => p.Value));
    }

    [Theory(DisplayName = "a variant's get, update and delete match the generated key and its discriminator (I1)")]
    [InlineData("int")]
    [InlineData("long")]
    public void A_variant_keyed_statements_carry_the_discriminator(string type)
    {
        var family = FamilyDescriptors.Of(Source(type));

        Assert.EndsWith("WHERE \"id\" = @k AND \"kind\" = @kind", FamilyDescriptors.Text(EntityStatements.Get(family.A, 7L), "postgres"));
        Assert.Equal("UPDATE \"f\" SET \"text\" = @s0 WHERE \"id\" = @key AND \"kind\" = @kind",
            FamilyDescriptors.Text(EntityStatements.Update(family.A, [7L, "t", "a"]), "sqlite"));
        Assert.Equal("DELETE FROM \"f\" WHERE \"id\" = @k AND \"kind\" = @kind",
            FamilyDescriptors.Text(EntityStatements.Delete(family.A, 7L), "postgres"));
        Assert.Equal("DELETE FROM \"f\" WHERE \"id\" = @k", FamilyDescriptors.Text(EntityStatements.Delete(family.Root, 7L), "postgres"));
    }

    [Theory(DisplayName = "a graph save of a generated-key family's root or variant is still ORMLITE043, naming the inherited key (AC6)")]
    [InlineData("R")]
    [InlineData("A")]
    public void A_graph_save_of_a_generated_key_family_is_refused(string type)
    {
        var error = Assert.Single(Generate.Analyze(new GraphSaveWriteModelAnalyzer(), Source("long") + """
            public static class Calls
            {
                public static System.Threading.Tasks.Task<GraphSaveResult> Save(OrmContext db, GraphSaveRequest<
            """ + type + "> request) => GraphSave.SaveAsync(db, request);\n}"));

        Assert.Equal("ORMLITE043", error.Id);
        Assert.Contains("'Id' is [DatabaseGenerated]", error.GetMessage());
    }
}
