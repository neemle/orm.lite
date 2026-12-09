using Neemle.OrmLite.Tests.Unit.WriteModel;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.SingleTable;

// ORML-521 (ORML-297 QA F-H): a single-table family whose root has a composite key of three or four parts names
// every part on every descriptor, in Order, and a variant's get, update and delete match every part and then its
// discriminator; five parts are ORMLITE040, the other side of the documented limit (docs/entities.md: 2 to 4
// non-nullable parts). The statement texts and the id set are typed by hand from the documentation, never read off
// the descriptor under test.
public sealed class FamilyKeyPartsStatementTests
{
    private const string Header = "[SingleTable(\"f\", \"kind\")] public abstract class R ";

    private const string Variants = """
        [Variant("a")] public sealed class A : R { public string Text { get; set; } = ""; }
        [Variant("b")] public sealed class B : R { public int N { get; set; } }
        """;

    private static readonly FamilyDescriptors Three = FamilyDescriptors.Of(
        Header + "{ [Key(Order = 1)] public Guid Tenant { get; set; } "
        + "[Key(Order = 2)] public int Year { get; set; } [Key(Order = 3)] public string Code { get; set; } = \"\"; }\n"
        + Variants);

    private static readonly FamilyDescriptors Four = FamilyDescriptors.Of(
        Header + "{ [Key(Order = 4)] public long Seq { get; set; } [Key(Order = 2)] public int Year { get; set; } "
        + "[Key(Order = 1)] public Guid Tenant { get; set; } "
        + "[Key(Order = 3)] public string Code { get; set; } = \"\"; }\n" + Variants);

    [Fact(DisplayName = "every descriptor of a three- or four-part family names every key part in Order")]
    public void Every_descriptor_declares_every_part_in_order()
    {
        foreach (var d in Three.All)
        {
            Assert.True(d.IsCompositeKey);
            Assert.Equal(["Tenant", "Year", "Code"], d.KeyColumns.Select(c => c.Property));
            Assert.DoesNotContain(d.SetColumns, c => c.Key);
        }
        foreach (var d in Four.All)
        {
            Assert.True(d.IsCompositeKey);
            Assert.Equal(["Tenant", "Year", "Code", "Seq"], d.KeyColumns.Select(c => c.Property));
            Assert.DoesNotContain(d.SetColumns, c => c.Key);
        }
        Assert.Equal(["Text"], Three.A.SetColumns.Select(c => c.Property));
        Assert.Equal(["Text"], Four.A.SetColumns.Select(c => c.Property));
    }

    [Theory(DisplayName = "a variant's update matches every key part and then its discriminator, in Order")]
    [InlineData("postgres")]
    [InlineData("sqlite")]
    public void An_update_matches_every_part_and_the_discriminator(string provider)
    {
        var tenant = Guid.NewGuid();

        var three = FamilyDescriptors.Text(EntityStatements.Update(Three.A, [tenant, 2020, "c", "t", "a"]), provider);
        var four = FamilyDescriptors.Text(EntityStatements.Update(Four.A, [5L, 2020, tenant, "c", "t", "a"]), provider);

        const string Set = "UPDATE \"f\" SET \"text\" = @s0 WHERE ";
        const string Parts = "\"tenant\" = @key0 AND \"year\" = @key1 AND \"code\" = @key2 AND ";
        Assert.Equal(Set + Parts + "\"kind\" = @kind", three);
        Assert.Equal(Set + Parts + "\"seq\" = @key3 AND \"kind\" = @kind", four);
    }

    [Theory(DisplayName = "a variant's delete and get match every part and then its kind, the root's only the parts")]
    [InlineData("postgres")]
    [InlineData("sqlite")]
    public void A_delete_and_a_get_match_every_part_and_the_discriminator(string provider)
    {
        var tenant = Guid.NewGuid();

        var three = FamilyDescriptors.Text(EntityStatements.DeleteByKey(Three.A, [tenant, 2020, "c"]), provider);
        var four = FamilyDescriptors.Text(EntityStatements.DeleteByKey(Four.A, [tenant, 2020, "c", 5L]), provider);
        var root = FamilyDescriptors.Text(EntityStatements.DeleteByKey(Four.Root, [tenant, 2020, "c", 5L]), provider);
        var get = FamilyDescriptors.Text(EntityStatements.GetByKey(Four.A, [tenant, 2020, "c", 5L]), provider);

        const string Delete = "DELETE FROM \"f\" WHERE \"tenant\" = @k0 AND \"year\" = @k1 AND \"code\" = @k2 AND ";
        Assert.Equal(Delete + "\"kind\" = @kind", three);
        Assert.Equal(Delete + "\"seq\" = @k3 AND \"kind\" = @kind", four);
        Assert.Equal(Delete + "\"seq\" = @k3", root);
        Assert.EndsWith("\"code\" = @k2 AND \"seq\" = @k3 AND \"kind\" = @kind", get);
    }

    [Fact(DisplayName = "a variant's insert of a three-part family writes every part, its column and its kind")]
    public void An_insert_writes_every_part()
    {
        var tenant = Guid.NewGuid();

        var statement = FamilyDescriptors.Compile(
            EntityStatements.Insert(Three.A, [tenant, 2020, "c", "t", "a"]), "sqlite");

        Assert.Equal("INSERT INTO \"f\" (\"tenant\", \"year\", \"code\", \"text\", \"kind\") "
            + "VALUES (@p0, @p1, @p2, @p3, @p4)", statement.Text);
        Assert.Equal([tenant, 2020, "c", "t", "a"], statement.Parameters.Select(p => p.Value));
    }

    [Fact(DisplayName = "a keyed statement of a variant refuses a key narrower than the family's before any SQL")]
    public void A_partial_key_is_refused()
    {
        Assert.Throws<ArgumentException>(() => EntityStatements.GetByKey(Three.A, [Guid.NewGuid(), 2020]));
        Assert.Throws<ArgumentException>(() => EntityStatements.DeleteByKey(Four.A, [Guid.NewGuid(), 2020, "c"]));
    }

    [Fact(DisplayName = "a family root with FIVE key parts is ORMLITE040 naming five parts")]
    public void Five_parts_are_refused()
    {
        var run = Generate.Run(Header + "{ [Key(Order = 1)] public int A { get; set; } "
            + "[Key(Order = 2)] public int B { get; set; } [Key(Order = 3)] public int C { get; set; } "
            + "[Key(Order = 4)] public int D { get; set; } [Key(Order = 5)] public int E { get; set; } }\n" + Variants);

        // The id set is the documented ORMLITE040; how many reports there are (observed: three, for a root with two
        // variants) is recorded on ORML-521 and not asserted.
        Assert.Equal(["ORMLITE040"], run.Ids.Distinct());
        Assert.All(run.Diagnostics, d => Assert.Contains("5 key parts", d.GetMessage()));
        Assert.Empty(run.CompileErrors);
    }
}
