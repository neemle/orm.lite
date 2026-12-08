using Neemle.OrmLite.Nodes;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.SingleTable;

// ORML-521 (ORML-297 QA F-G): the root write marks of a single-table family COMBINED reach every descriptor and every
// keyed statement of a variant: [Version] with a generated long key, with a composite key, with marks inherited from an
// abstract base of the root, and with a string key. The statement texts are typed by hand from docs/entities.md (a
// variant's insert writes version 1; its update and delete match every key part, its discriminator and the version, in
// that order).
public sealed class CombinedRootMarksDescriptorTests
{
    private const string Header = "[SingleTable(\"f\", \"kind\")] public abstract class R ";

    private const string Rev = "[Version] public long Rev { get; set; } ";

    private const string Variants = """
        [Variant("a")] public sealed class A : R { public string Text { get; set; } = ""; }
        [Variant("b")] public sealed class B : R { public int N { get; set; } }
        """;

    private static readonly FamilyDescriptors Generated = FamilyDescriptors.Of(
        Header + "{ [Key, DatabaseGenerated] public long Id { get; set; } " + Rev + "}\n" + Variants);

    private static readonly FamilyDescriptors Composite = FamilyDescriptors.Of(
        Header + "{ [Key(Order = 1)] public Guid Tenant { get; set; } [Key(Order = 2)] public int No { get; set; } "
        + Rev + "}\n" + Variants);

    private static readonly FamilyDescriptors Inherited = FamilyDescriptors.Of(
        "public abstract class Audited { [Key] public Guid Id { get; set; } " + Rev + "}\n"
        + Header + ": Audited { }\n" + Variants);

    private static readonly FamilyDescriptors StringKey = FamilyDescriptors.Of(
        Header + "{ [Key] public string Code { get; set; } = \"\"; " + Rev + "}\n" + Variants);

    [Fact(DisplayName = "a root generated long key with a [Version] is on every descriptor, neither a set column")]
    public void A_generated_key_and_a_version_reach_every_descriptor()
    {
        foreach (var d in Generated.All)
        {
            Assert.True(d.KeyGenerated);
            Assert.False(d.IsCompositeKey);
            Assert.Equal((("Id", "id"), ColumnType.Int64), ((d.SoleKey!.Property, d.SoleKey.Column), d.SoleKey.Type));
            Assert.Equal(("Rev", "rev"), (d.Version!.Property, d.Version.Column));
            Assert.DoesNotContain(d.SoleKey, d.SetColumns);
            Assert.DoesNotContain(d.Version, d.SetColumns);
        }
        Assert.Equal(["Text"], Generated.A.SetColumns.Select(c => c.Property));
        Assert.Equal(["Text", "N"], Generated.Root.SetColumns.Select(c => c.Property));
    }

    [Fact(DisplayName = "a root composite key with a [Version] is on every descriptor, and neither is a set column")]
    public void A_composite_key_and_a_version_reach_every_descriptor()
    {
        foreach (var d in Composite.All)
        {
            Assert.True(d.IsCompositeKey);
            Assert.False(d.KeyGenerated);
            Assert.Equal(["Tenant", "No"], d.KeyColumns.Select(c => c.Property));
            Assert.Equal(("Rev", "rev"), (d.Version!.Property, d.Version.Column));
            Assert.DoesNotContain(d.SetColumns, c => c.Key);
            Assert.DoesNotContain(d.Version, d.SetColumns);
        }
        Assert.Equal(["Text"], Composite.A.SetColumns.Select(c => c.Property));
    }

    [Theory(DisplayName = "a [Version] with a key inherited from the root's base class, or a string key, is on all")]
    [InlineData("inherited")]
    [InlineData("string")]
    public void Inherited_and_string_keys_reach_every_descriptor(string shape)
    {
        var family = shape == "inherited" ? Inherited : StringKey;

        foreach (var d in family.All)
        {
            Assert.False(d.KeyGenerated);
            Assert.False(d.IsCompositeKey);
            Assert.Equal(shape == "inherited" ? "Id" : "Code", d.SoleKey!.Property);
            Assert.Equal(("Rev", "rev"), (d.Version!.Property, d.Version.Column));
            Assert.DoesNotContain(d.Version, d.SetColumns);
        }
        Assert.Equal(["Text"], family.A.SetColumns.Select(c => c.Property));
    }

    [Theory(DisplayName = "a variant's insert of a generated-key family writes version 1, kind and key")]
    [InlineData("postgres")]
    [InlineData("sqlite")]
    public void A_generated_key_insert_writes_the_version_and_returns_the_key(string provider)
    {
        var statement = FamilyDescriptors.Compile(EntityStatements.Insert(Generated.A, [0L, 9L, "t", "a"]), provider);

        Assert.Equal("INSERT INTO \"f\" (\"rev\", \"text\", \"kind\") VALUES (@p0, @p1, @p2) RETURNING \"id\"",
            statement.Text);
        Assert.Equal([1L, "t", "a"], statement.Parameters.Select(p => p.Value));
    }

    [Theory(DisplayName = "a variant's insert of a composite, inherited or string key family writes version 1")]
    [InlineData("postgres")]
    [InlineData("sqlite")]
    public void An_insert_writes_the_version_and_the_discriminator(string provider)
    {
        var tenant = Guid.NewGuid();

        var composite = FamilyDescriptors.Compile(
            EntityStatements.Insert(Composite.A, [tenant, 2, 9L, "t", "a"]), provider);
        var inherited = FamilyDescriptors.Compile(
            EntityStatements.Insert(Inherited.A, [tenant, 9L, "t", "a"]), provider);
        var text = FamilyDescriptors.Compile(EntityStatements.Insert(StringKey.A, ["k", 9L, "t", "a"]), provider);

        Assert.Equal("INSERT INTO \"f\" (\"tenant\", \"no\", \"rev\", \"text\", \"kind\") "
            + "VALUES (@p0, @p1, @p2, @p3, @p4)", composite.Text);
        Assert.Equal([tenant, 2, 1L, "t", "a"], composite.Parameters.Select(p => p.Value));
        Assert.Equal("INSERT INTO \"f\" (\"id\", \"rev\", \"text\", \"kind\") VALUES (@p0, @p1, @p2, @p3)",
            inherited.Text);
        Assert.Equal([tenant, 1L, "t", "a"], inherited.Parameters.Select(p => p.Value));
        Assert.Equal("INSERT INTO \"f\" (\"code\", \"rev\", \"text\", \"kind\") VALUES (@p0, @p1, @p2, @p3)",
            text.Text);
        Assert.Equal(["k", 1L, "t", "a"], text.Parameters.Select(p => p.Value));
    }

    [Theory(DisplayName = "a variant's update matches the key, its kind and the version, and advances the version")]
    [InlineData("postgres")]
    [InlineData("sqlite")]
    public void An_update_matches_the_key_the_discriminator_and_the_version(string provider)
    {
        var tenant = Guid.NewGuid();

        var generated = FamilyDescriptors.Text(EntityStatements.Update(Generated.A, [7L, 4L, "t", "a"]), provider);
        var composite = FamilyDescriptors.Text(
            EntityStatements.Update(Composite.A, [tenant, 2, 4L, "t", "a"]), provider);
        var inherited = FamilyDescriptors.Text(
            EntityStatements.Update(Inherited.A, [tenant, 4L, "t", "a"]), provider);
        var text = FamilyDescriptors.Text(EntityStatements.Update(StringKey.A, ["k", 4L, "t", "a"]), provider);

        const string Set = "UPDATE \"f\" SET \"text\" = @s0, \"rev\" = \"rev\" + 1 WHERE ";
        Assert.Equal(Set + "\"id\" = @key AND \"kind\" = @kind AND \"rev\" = @v", generated);
        Assert.Equal(Set + "\"tenant\" = @key0 AND \"no\" = @key1 AND \"kind\" = @kind AND \"rev\" = @v", composite);
        Assert.Equal(Set + "\"id\" = @key AND \"kind\" = @kind AND \"rev\" = @v", inherited);
        Assert.Equal(Set + "\"code\" = @key AND \"kind\" = @kind AND \"rev\" = @v", text);
    }

    [Theory(DisplayName = "a variant's delete matches every key part, its kind and the version, in that order")]
    [InlineData("postgres")]
    [InlineData("sqlite")]
    public void A_delete_matches_the_key_the_discriminator_and_the_version(string provider)
    {
        var tenant = Guid.NewGuid();

        var generated = FamilyDescriptors.Text(EntityStatements.DeleteByKey(Generated.A, [7L], 4L), provider);
        var composite = FamilyDescriptors.Text(EntityStatements.DeleteByKey(Composite.A, [tenant, 2], 4L), provider);
        var inherited = FamilyDescriptors.Text(EntityStatements.DeleteByKey(Inherited.A, [tenant], 4L), provider);
        var text = FamilyDescriptors.Text(EntityStatements.DeleteByKey(StringKey.A, ["k"], 4L), provider);

        const string Delete = "DELETE FROM \"f\" WHERE ";
        Assert.Equal(Delete + "\"id\" = @k AND \"kind\" = @kind AND \"rev\" = @v", generated);
        Assert.Equal(Delete + "\"tenant\" = @k0 AND \"no\" = @k1 AND \"kind\" = @kind AND \"rev\" = @v", composite);
        Assert.Equal(Delete + "\"id\" = @k AND \"kind\" = @kind AND \"rev\" = @v", inherited);
        Assert.Equal(Delete + "\"code\" = @k AND \"kind\" = @kind AND \"rev\" = @v", text);
    }

    [Fact(DisplayName = "a variant's get matches its kind after the key, and the root's get only the key")]
    public void A_get_carries_the_discriminator_after_the_key()
    {
        var tenant = Guid.NewGuid();

        var composite = FamilyDescriptors.Text(EntityStatements.GetByKey(Composite.A, [tenant, 2]), "postgres");
        var compositeRoot = FamilyDescriptors.Text(
            EntityStatements.GetByKey(Composite.Root, [tenant, 2]), "postgres");
        var text = FamilyDescriptors.Text(EntityStatements.Get(StringKey.A, "k"), "postgres");
        var textRoot = FamilyDescriptors.Text(EntityStatements.Get(StringKey.Root, "k"), "postgres");

        Assert.EndsWith("WHERE \"tenant\" = @k0 AND \"no\" = @k1 AND \"kind\" = @kind", composite);
        Assert.EndsWith("WHERE \"tenant\" = @k0 AND \"no\" = @k1", compositeRoot);
        Assert.EndsWith("WHERE \"code\" = @k AND \"kind\" = @kind", text);
        Assert.EndsWith("WHERE \"code\" = @k", textRoot);
    }

    // ORML-521 delta (s803 review F-1, F-7 and F-9): the root's own versioned statements, the key shapes the first
    // combinations did not reach, the full text of a get on both providers, and variant B's set columns.
    private static readonly FamilyDescriptors ThreeVersioned = FamilyDescriptors.Of(
        Header + "{ [Key(Order = 1)] public Guid Tenant { get; set; } [Key(Order = 2)] public int Year { get; set; } "
        + "[Key(Order = 3)] public string Code { get; set; } = \"\"; " + Rev + "}\n" + Variants);

    private static readonly FamilyDescriptors FourVersioned = FamilyDescriptors.Of(
        Header + "{ [Key(Order = 4)] public long Seq { get; set; } [Key(Order = 2)] public int Year { get; set; } "
        + "[Key(Order = 1)] public Guid Tenant { get; set; } [Key(Order = 3)] public string Code { get; set; } = \"\"; "
        + Rev + "}\n" + Variants);

    private static readonly FamilyDescriptors InheritedComposite = FamilyDescriptors.Of(
        "public abstract class Stamped { [Key(Order = 2)] public int No { get; set; } "
        + "[Key(Order = 1)] public Guid Tenant { get; set; } " + Rev + "}\n" + Header + ": Stamped { }\n" + Variants);

    private static readonly FamilyDescriptors IntGenerated = FamilyDescriptors.Of(
        Header + "{ [Key, DatabaseGenerated] public int Id { get; set; } " + Rev + "}\n" + Variants);

    [Theory(DisplayName = "the root's delete by key matches the version too, for every combined shape")]
    [InlineData("postgres")]
    [InlineData("sqlite")]
    public void A_root_delete_matches_the_version(string provider)
    {
        var tenant = Guid.NewGuid();

        var generated = FamilyDescriptors.Text(EntityStatements.DeleteByKey(Generated.Root, [7L], 4L), provider);
        var composite = FamilyDescriptors.Text(EntityStatements.DeleteByKey(Composite.Root, [tenant, 2], 4L), provider);
        var inherited = FamilyDescriptors.Text(EntityStatements.DeleteByKey(Inherited.Root, [tenant], 4L), provider);
        var text = FamilyDescriptors.Text(EntityStatements.DeleteByKey(StringKey.Root, ["k"], 4L), provider);

        const string Delete = "DELETE FROM \"f\" WHERE ";
        Assert.Equal(Delete + "\"id\" = @k AND \"rev\" = @v", generated);
        Assert.Equal(Delete + "\"tenant\" = @k0 AND \"no\" = @k1 AND \"rev\" = @v", composite);
        Assert.Equal(Delete + "\"id\" = @k AND \"rev\" = @v", inherited);
        Assert.Equal(Delete + "\"code\" = @k AND \"rev\" = @v", text);
    }

    [Theory(DisplayName = "the root's update matches the instance's kind and the version, for every combined shape")]
    [InlineData("postgres")]
    [InlineData("sqlite")]
    public void A_root_update_matches_the_kind_and_the_version(string provider)
    {
        var tenant = Guid.NewGuid();

        var generated = FamilyDescriptors.Text(
            EntityStatements.Update(Generated.Root, [7L, 4L, "t", 5, "a"]), provider);
        var composite = FamilyDescriptors.Text(
            EntityStatements.Update(Composite.Root, [tenant, 2, 4L, "t", 5, "a"]), provider);
        var inherited = FamilyDescriptors.Text(
            EntityStatements.Update(Inherited.Root, [tenant, 4L, "t", 5, "a"]), provider);
        var text = FamilyDescriptors.Text(EntityStatements.Update(StringKey.Root, ["k", 4L, "t", 5, "a"]), provider);

        const string Set = "UPDATE \"f\" SET \"text\" = @s0, \"n\" = @s1, \"rev\" = \"rev\" + 1 WHERE ";
        Assert.Equal(Set + "\"id\" = @key AND \"kind\" = @kind AND \"rev\" = @v", generated);
        Assert.Equal(Set + "\"tenant\" = @key0 AND \"no\" = @key1 AND \"kind\" = @kind AND \"rev\" = @v", composite);
        Assert.Equal(Set + "\"id\" = @key AND \"kind\" = @kind AND \"rev\" = @v", inherited);
        Assert.Equal(Set + "\"code\" = @key AND \"kind\" = @kind AND \"rev\" = @v", text);
    }

    [Theory(DisplayName = "a [Version] with a three- or four-part key follows every part and the kind, in that order")]
    [InlineData("postgres")]
    [InlineData("sqlite")]
    public void A_version_follows_every_part_of_a_three_or_four_part_key(string provider)
    {
        var tenant = Guid.NewGuid();

        foreach (var d in ThreeVersioned.All.Concat(FourVersioned.All))
        {
            Assert.True(d.IsCompositeKey);
            Assert.Equal(("Rev", "rev"), (d.Version!.Property, d.Version.Column));
            Assert.DoesNotContain(d.Version, d.SetColumns);
        }
        Assert.Equal(["Tenant", "Year", "Code"], ThreeVersioned.Root.KeyColumns.Select(c => c.Property));
        Assert.Equal(["Tenant", "Year", "Code", "Seq"], FourVersioned.Root.KeyColumns.Select(c => c.Property));

        var three = FamilyDescriptors.Text(
            EntityStatements.Update(ThreeVersioned.A, [tenant, 2020, "c", 4L, "t", "a"]), provider);
        var four = FamilyDescriptors.Text(
            EntityStatements.Update(FourVersioned.A, [5L, 2020, tenant, "c", 4L, "t", "a"]), provider);
        var threeDelete = FamilyDescriptors.Compile(
            EntityStatements.DeleteByKey(ThreeVersioned.A, [tenant, 2020, "c"], 4L), provider);
        var fourDelete = FamilyDescriptors.Compile(
            EntityStatements.DeleteByKey(FourVersioned.A, [tenant, 2020, "c", 5L], 4L), provider);
        var fourRoot = FamilyDescriptors.Text(
            EntityStatements.DeleteByKey(FourVersioned.Root, [tenant, 2020, "c", 5L], 4L), provider);

        const string Set = "UPDATE \"f\" SET \"text\" = @s0, \"rev\" = \"rev\" + 1 WHERE ";
        const string Update = "\"tenant\" = @key0 AND \"year\" = @key1 AND \"code\" = @key2 AND ";
        Assert.Equal(Set + Update + "\"kind\" = @kind AND \"rev\" = @v", three);
        Assert.Equal(Set + Update + "\"seq\" = @key3 AND \"kind\" = @kind AND \"rev\" = @v", four);
        const string Delete = "DELETE FROM \"f\" WHERE \"tenant\" = @k0 AND \"year\" = @k1 AND \"code\" = @k2 AND ";
        Assert.Equal(Delete + "\"kind\" = @kind AND \"rev\" = @v", threeDelete.Text);
        Assert.Equal([tenant, 2020, "c", "a", 4L], threeDelete.Parameters.Select(p => p.Value));
        Assert.Equal(Delete + "\"seq\" = @k3 AND \"kind\" = @kind AND \"rev\" = @v", fourDelete.Text);
        Assert.Equal([tenant, 2020, "c", 5L, "a", 4L], fourDelete.Parameters.Select(p => p.Value));
        Assert.Equal(Delete + "\"seq\" = @k3 AND \"rev\" = @v", fourRoot);
    }

    [Theory(DisplayName = "a composite key inherited against its Order is ordered by Order, with a [Version]")]
    [InlineData("postgres")]
    [InlineData("sqlite")]
    public void An_inherited_composite_key_is_ordered_by_its_order_with_a_version(string provider)
    {
        var tenant = Guid.NewGuid();

        foreach (var d in InheritedComposite.All)
        {
            Assert.True(d.IsCompositeKey);
            Assert.Equal(["Tenant", "No"], d.KeyColumns.Select(c => c.Property));
            Assert.Equal(("Rev", "rev"), (d.Version!.Property, d.Version.Column));
            Assert.DoesNotContain(d.SetColumns, c => c.Key);
        }
        var update = FamilyDescriptors.Text(
            EntityStatements.Update(InheritedComposite.A, [2, tenant, 4L, "t", "a"]), provider);
        var delete = FamilyDescriptors.Compile(
            EntityStatements.DeleteByKey(InheritedComposite.A, [tenant, 2], 4L), provider);

        Assert.Equal("UPDATE \"f\" SET \"text\" = @s0, \"rev\" = \"rev\" + 1 WHERE \"tenant\" = @key0 AND "
            + "\"no\" = @key1 AND \"kind\" = @kind AND \"rev\" = @v", update);
        Assert.Equal("DELETE FROM \"f\" WHERE \"tenant\" = @k0 AND \"no\" = @k1 AND \"kind\" = @kind AND \"rev\" = @v",
            delete.Text);
        Assert.Equal([tenant, 2, "a", 4L], delete.Parameters.Select(p => p.Value));
    }

    [Theory(DisplayName = "a generated INT key with a [Version]: the insert returns it, update and delete match it")]
    [InlineData("postgres")]
    [InlineData("sqlite")]
    public void A_generated_int_key_with_a_version_reaches_every_statement(string provider)
    {
        foreach (var d in IntGenerated.All)
        {
            Assert.True(d.KeyGenerated);
            Assert.Equal((("Id", "id"), ColumnType.Int32), ((d.SoleKey!.Property, d.SoleKey.Column), d.SoleKey.Type));
            Assert.Equal(("Rev", "rev"), (d.Version!.Property, d.Version.Column));
            Assert.DoesNotContain(d.SoleKey, d.SetColumns);
        }
        var insert = FamilyDescriptors.Compile(EntityStatements.Insert(IntGenerated.A, [0, 9L, "t", "a"]), provider);
        var update = FamilyDescriptors.Text(EntityStatements.Update(IntGenerated.A, [7, 4L, "t", "a"]), provider);
        var delete = FamilyDescriptors.Text(EntityStatements.DeleteByKey(IntGenerated.A, [7], 4L), provider);

        Assert.Equal("INSERT INTO \"f\" (\"rev\", \"text\", \"kind\") VALUES (@p0, @p1, @p2) RETURNING \"id\"",
            insert.Text);
        Assert.Equal([1L, "t", "a"], insert.Parameters.Select(p => p.Value));
        Assert.Equal("UPDATE \"f\" SET \"text\" = @s0, \"rev\" = \"rev\" + 1 WHERE \"id\" = @key AND \"kind\" = @kind "
            + "AND \"rev\" = @v", update);
        Assert.Equal("DELETE FROM \"f\" WHERE \"id\" = @k AND \"kind\" = @kind AND \"rev\" = @v", delete);
    }

    [Theory(DisplayName = "a variant's get is the whole select, the key and then its kind, on both providers")]
    [InlineData("postgres")]
    [InlineData("sqlite")]
    public void A_get_is_the_whole_select_with_the_key_and_the_kind(string provider)
    {
        var tenant = Guid.NewGuid();

        var composite = FamilyDescriptors.Text(EntityStatements.GetByKey(Composite.A, [tenant, 2]), provider);
        var compositeRoot = FamilyDescriptors.Text(EntityStatements.GetByKey(Composite.Root, [tenant, 2]), provider);
        var text = FamilyDescriptors.Text(EntityStatements.Get(StringKey.A, "k"), provider);

        Assert.Equal("SELECT * FROM \"f\" WHERE \"tenant\" = @k0 AND \"no\" = @k1 AND \"kind\" = @kind", composite);
        Assert.Equal("SELECT * FROM \"f\" WHERE \"tenant\" = @k0 AND \"no\" = @k1", compositeRoot);
        Assert.Equal("SELECT * FROM \"f\" WHERE \"code\" = @k AND \"kind\" = @kind", text);
    }

    [Fact(DisplayName = "variant B's set columns are its own column only, in every shape")]
    public void Variant_b_sets_only_its_own_column()
    {
        foreach (var family in new[] { Generated, Composite, Inherited, StringKey, ThreeVersioned, FourVersioned,
                     InheritedComposite, IntGenerated })
            Assert.Equal(["N"], family.B.SetColumns.Select(c => c.Property));
    }
}
