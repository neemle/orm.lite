using Microsoft.CodeAnalysis;

namespace Neemle.OrmLite.Tests.Unit.WriteModel;

/// <summary>
/// ORML-262: a mapping attribute declared on a property is in effect on every property that overrides it (the attributes
/// are inherited, as in C#). Each case builds one entity over a Base, Mid and Row override chain three ways: with the
/// attributes spread over Base and Mid so that Row does not repeat them, with them repeated on Row's own declaration (the
/// expectation), and with none at all (so the case proves the attributes change what the generator writes).
/// </summary>
public sealed class InheritedAttributesThroughOverridesTests
{
    private const string Cascade = "Neemle.OrmLite.Nodes.ReferentialAction.Cascade";

    private const string Restrict = "Neemle.OrmLite.Nodes.ReferentialAction.Restrict";

    /// <summary>One property of the entity: the attributes it carries at each level of the chain and the ones in effect.</summary>
    private sealed record Member(string Type, string Name, string Base, string Mid, string Row, string Expected, bool GetOnly = false);

    private sealed record Case(string Shared, string Own, params Member[] Members)
    {
        /// <summary>Attributes of the Row class itself.</summary>
        public string Class { get; init; } = "";

        public BuildProperties Build { get; init; } = BuildProperties.None;
    }

    private static Member Inherited(string type, string name, string attributes, bool getOnly = false) =>
        new(type, name, attributes, "", "", attributes, getOnly);

    private const string Key = "[Key] public long Id { get; set; }";

    private const string Owner = "[Table(\"owners\")] public class Owner { [Key] public int Id { get; set; } }";

    private const string Tag = "[Table(\"tags\")] public class Tag { [Key] public int Id { get; set; } }";

    private const string GuidKey = "[Key] public Guid Id { get; set; }";

    private const string GuidTag = "[Table(\"tags\")] public class Tag { [Key] public Guid Id { get; set; } }";

    private const string TagList = "System.Collections.Generic.List<Tag>";

    private const string Link = "[ManyToMany(\"row_tags\", \"row_id\", \"tag_id\")]";

    private static readonly Dictionary<string, Case> Cases = new()
    {
        ["Key"] = new("", "", Inherited("System.Guid", "Code", "[Key]")),
        ["KeyOrder"] = new("", "", Inherited("System.Guid", "OrderId", "[Key(Order = 1)]"),
            Inherited("string", "Code", "[Key(Order = 2)]")),
        ["KeyWithoutSetter"] = new("", "", Inherited("System.Guid", "Code", "[Key]", getOnly: true)),
        ["Column"] = new("", Key, Inherited("string", "Label", "[Column(\"label_text\")]")),
        ["NotAColumn"] = new("", Key, Inherited("string", "Secret", "[NotAColumn]")),
        ["Numeric"] = new("", Key, Inherited("decimal", "Amount", "[Numeric(18, 4)]")),
        ["JsonColumn"] = new(
            "public sealed record Prefs(string Theme); public static class Codec { public static string Write<T>(T value) => \"{}\"; "
            + "public static T Read<T>(string json) => default!; }",
            Key, Inherited("Prefs", "Settings", "[JsonColumn]")) { Build = BuildProperties.Of("OrmLiteJsonCodec", "Fixture.Codec") },
        ["CalculatedLower"] = new("", Key + " public string Name { get; set; } = \"\";",
            Inherited("string", "NameLower", "[CalculatedLower(\"Name\")]")),
        ["Index"] = new("", Key, Inherited("string", "Name", "[Index(Name = \"ix_rows_name\")]")),
        ["IndexTwice"] = new("", Key,
            Inherited("string", "Name", "[Index(Name = \"ix_rows_a\")] [Index(Name = \"ix_rows_b\", Unique = true)]")),
        ["Reference"] = new(Owner, Key + " public int OwnerRef { get; set; }",
            Inherited("Owner?", "Owner", "[Reference(\"OwnerRef\")]")),
        ["ForeignKey"] = new(Owner, Key + " public int? OwnerId { get; set; }",
            Inherited("Owner?", "Owner", $"[ForeignKey(\"fk_rows_owner\", {Cascade})]")),
        ["ManyToMany"] = new(Tag, Key, Inherited(TagList, "Tags", Link)),
        ["LinkForeignKey"] = new(GuidTag, GuidKey, new Member(TagList, "Tags", Link,
            $"[LinkForeignKey(Neemle.OrmLite.LinkForeignKeyEnd.Source, \"fk_row_tags_row\", {Cascade})]", "",
            $"{Link} [LinkForeignKey(Neemle.OrmLite.LinkForeignKeyEnd.Source, \"fk_row_tags_row\", {Cascade})]")),
        ["OneToOne"] = new(
            "[Table(\"owners\")] public class Owner { [Key] public int Id { get; set; } "
            + "[InverseOneToOne(\"Owner\")] public Row? Row { get; set; } }",
            Key + " public int? OwnerId { get; set; }",
            new Member("Owner?", "Owner", "[OneToOne(\"OwnerId\", \"Row\")]", "[OneToOneUnique(\"uq_rows_owner\")]",
                $"[ForeignKey(\"fk_rows_owner\", {Restrict})]",
                $"[OneToOne(\"OwnerId\", \"Row\")] [OneToOneUnique(\"uq_rows_owner\")] [ForeignKey(\"fk_rows_owner\", {Restrict})]")),
        ["InverseOneToOne"] = new(
            "[Table(\"kids\")] public class Kid { [Key] public int Id { get; set; } public long? RowId { get; set; } "
            + $"[OneToOne(\"RowId\", \"Kid\")] [OneToOneUnique(\"uq_kids_row\")] [ForeignKey(\"fk_kids_row\", {Restrict})] "
            + "public Row? Parent { get; set; } }",
            Key, Inherited("Kid?", "Kid", "[InverseOneToOne(\"Parent\")]")),
        ["RelationLoad"] = new(Owner, Key + " public int? OwnerId { get; set; }",
            Inherited("Owner?", "Owner", "[RelationLoad(Neemle.OrmLite.RelationLoadMode.Eager)]"))
        {
            Class = "[RelationLoadLimits(MaxDepth = 1, MaxPaths = 1, MaxNodes = 1, MaxRoots = 1, MaxRelatedRows = 1, MaxStatements = 1)]",
        },
        ["SeveralKeys"] = new("", Key, Inherited("System.Guid", "Code", "[Key]")),
        // The nearest declaration of an attribute class supplies it, whole: Mid's [Column] beats Base's, Row's own beats both,
        // and a restated AllowMultiple [Index] or a restated [ForeignKey] replaces the inherited ones instead of adding to them.
        ["ColumnNearest"] = new("", Key, new Member("string", "Label", "[Column(\"base_col\")]", "[Column(\"mid_col\")]", "",
            "[Column(\"mid_col\")]")),
        ["ColumnRestated"] = new("", Key, new Member("string", "Label", "[Column(\"base_col\")]", "", "[Column(\"row_col\")]",
            "[Column(\"row_col\")]")),
        ["IndexRestated"] = new("", Key, new Member("string", "Name", "[Index(Name = \"ix_rows_a\")] [Index(Name = \"ix_rows_b\")]", "",
            "[Index(Name = \"ix_rows_c\")]", "[Index(Name = \"ix_rows_c\")]")),
        ["ForeignKeyRestated"] = new(Owner, Key + " public int? OwnerId { get; set; }", new Member("Owner?", "Owner",
            $"[ForeignKey(\"fk_rows_a\", {Cascade})]", "", $"[ForeignKey(\"fk_rows_b\", {Restrict})]",
            $"[ForeignKey(\"fk_rows_b\", {Restrict})]")),
        ["Version"] = new("", Key, Inherited("long", "Revision", "[Version]")),
        ["DatabaseGenerated"] = new("", "public string Note { get; set; } = \"\";", Inherited("long", "Id", "[Key] [DatabaseGenerated]")),
    };

    /// <summary>The cases whose entity is refused with a diagnostic (the same one with or without the override).</summary>
    private static readonly HashSet<string> Refused = ["KeyWithoutSetter", "SeveralKeys"];

    private static string Body(Member member) => member.GetOnly
        ? $"{{ get => base.{member.Name}; }}"
        : $"{{ get => base.{member.Name}; set => base.{member.Name} = value; }}";

    /// <summary>The same entity with the given attributes at each level of the chain (Base, Mid, Row).</summary>
    private static string Chain(Case c, Func<Member, string> atBase, Func<Member, string> atMid, Func<Member, string> atRow) =>
        c.Shared
        + "\npublic abstract class Base { "
        + string.Join(" ", c.Members.Select(m => $"{atBase(m)} public virtual {m.Type} {m.Name} {{ get; set; }}")) + " }"
        + "\npublic abstract class Mid : Base { "
        + string.Join(" ", c.Members.Select(m => $"{atMid(m)} public override {m.Type} {m.Name} {Body(m)}")) + " }"
        + "\n" + c.Class + "[Table(\"rows\")] public sealed class Row : Mid { " + c.Own + " "
        + string.Join(" ", c.Members.Select(m => $"{atRow(m)} public override {m.Type} {m.Name} {Body(m)}")) + " }";

    private static string None(Member member) => "";

    // The generated text and the messages name the fixture assembly, which is unique per run.
    private static string Plain(string text) => System.Text.RegularExpressions.Regex.Replace(text, "Fixture[0-9a-f]{32}", "Fixture");

    private static (string Text, string[] Diagnostics, string[] CompileErrors) Run(
        string source, BuildProperties build, params MetadataReference[] libraries)
    {
        var result = Generate.Run(source, build, libraries);
        return (Plain(result.Text), result.Diagnostics.Select(d => Plain(d.Id + " " + d.GetMessage())).OrderBy(d => d).ToArray(),
            result.CompileErrors.Select(d => d.Id + " " + d.GetMessage()).ToArray());
    }

    [Theory(DisplayName = "AC-262-01/02 an override that does not repeat an attribute has it, as if declared on the property itself")]
    [InlineData("Key")]
    [InlineData("KeyOrder")]
    [InlineData("KeyWithoutSetter")]
    [InlineData("Column")]
    [InlineData("NotAColumn")]
    [InlineData("Numeric")]
    [InlineData("JsonColumn")]
    [InlineData("CalculatedLower")]
    [InlineData("Index")]
    [InlineData("IndexTwice")]
    [InlineData("Reference")]
    [InlineData("ForeignKey")]
    [InlineData("ManyToMany")]
    [InlineData("LinkForeignKey")]
    [InlineData("OneToOne")]
    [InlineData("InverseOneToOne")]
    [InlineData("RelationLoad")]
    [InlineData("SeveralKeys")]
    [InlineData("ColumnNearest")]
    [InlineData("ColumnRestated")]
    [InlineData("IndexRestated")]
    [InlineData("ForeignKeyRestated")]
    [InlineData("Version")]
    [InlineData("DatabaseGenerated")]
    public void The_attribute_is_in_effect_on_the_override_chain(string name)
    {
        var c = Cases[name];

        // The expectation: the attributes repeated on the overriding property, which is what an override had to do before.
        var expected = Run(Chain(c, None, None, m => m.Expected), c.Build);
        var chained = Run(Chain(c, m => m.Base, m => m.Mid, m => m.Row), c.Build);
        var bare = Run(Chain(c, None, None, None), c.Build);

        Assert.Empty(expected.CompileErrors);
        Assert.True(Refused.Contains(name) == expected.Diagnostics.Length > 0, string.Join("\n", expected.Diagnostics));
        Assert.Equal(expected.Diagnostics, chained.Diagnostics);
        Assert.Equal(expected.CompileErrors, chained.CompileErrors);
        Assert.Equal(expected.Text, chained.Text);
        Assert.NotEqual(bare.Diagnostics.Append(bare.Text), expected.Diagnostics.Append(expected.Text));
    }

    [Fact(DisplayName = "AC-262-01 a [Key] declared in a referenced assembly is in effect on the override of it")]
    public void A_key_of_a_referenced_base_is_in_effect_on_the_override()
    {
        var library = Generate.Library(
            "public abstract class Base { [Key] public virtual Guid Code { get; set; } } public abstract class Mid : Base { }");

        var result = Generate.Run(
            "[Table(\"rows\")] public sealed class Row : Library.Mid { public override Guid Code { get => base.Code; "
            + "set => base.Code = value; } public string Note { get; set; } = \"\"; }", library);

        Assert.Empty(result.Diagnostics);
        Assert.Empty(result.CompileErrors);
        Assert.Contains(".Property(\"Code\", \"code\", Nodes.ColumnType.Uuid, false, true)", result.Flat());
    }

    [Fact(DisplayName = "AC-262-03 every instance of an inherited AllowMultiple attribute is kept, once")]
    public void Every_inherited_index_is_written_once()
    {
        var c = Cases["IndexTwice"];

        var text = Run(Chain(c, m => m.Base, m => m.Mid, m => m.Row), c.Build).Text;

        // An absolute check: the comparison above is made with the same code on both sides, so a reading that drops the
        // second instance of the attribute would drop it from the expectation too.
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Count(text, @"\.Index\("));
        Assert.Equal(["ix_rows_a", "ix_rows_b"],
            System.Text.RegularExpressions.Regex.Matches(text, @"\.Index\(""(ix_rows_[a-z])""").Select(m => m.Groups[1].Value)
                .Order());
    }

    [Theory(DisplayName = "AC-262-02 an attribute of the same simple name from another namespace is not the mapping attribute")]
    [InlineData("[Library.Key]", "")]
    [InlineData("", "[Library.Key]")]
    [InlineData("[Other.Key]", "")]
    [InlineData("", "[Other.Key]")]
    public void A_lookalike_key_is_no_key(string atBase, string atRow)
    {
        var library = Generate.Library("public sealed class KeyAttribute : Attribute { }");
        string Source(string onBase, string onRow) =>
            "public static class Other { public sealed class KeyAttribute : Attribute { } } "
            + $"public abstract class Base {{ {onBase} public virtual long Code {{ get; set; }} }} "
            + "[Table(\"rows\")] public sealed class Row : Base { [Key] public long Id { get; set; } "
            + $"{onRow} public override long Code {{ get => base.Code; set => base.Code = value; }} }}";

        var lookalike = Run(Source(atBase, atRow), BuildProperties.None, library);
        var control = Run(Source("", ""), BuildProperties.None, library);

        Assert.Empty(lookalike.CompileErrors);
        Assert.Equal(control.Diagnostics, lookalike.Diagnostics);
        Assert.Equal(control.Text, lookalike.Text);
        Assert.Contains(".Property(\"Code\", \"code\", Nodes.ColumnType.Int64, false, false)", 
            System.Text.RegularExpressions.Regex.Replace(lookalike.Text, @"\s+", " "));
    }

    private const string KeyedBase = "public abstract class Base { [Key] public virtual Guid Code { get; set; } }";

    private const string TagRow = "[Table(\"rows\")] public sealed class Row { [Key] public Guid Id { get; set; } "
        + "[ManyToMany(\"row_tags\", \"row_id\", \"tag_id\")] public System.Collections.Generic.List<Tag> Tags { get; set; } = new(); }";

    [Theory(DisplayName = "AC-262-02 a key left out with [NotAColumn] on an override is not the key a link to the entity targets")]
    [InlineData("[NotAColumn]")]
    [InlineData("[Key] [NotAColumn]")]
    public void An_excluded_key_is_not_the_link_target(string onOverride)
    {
        var result = Generate.Run(
            KeyedBase
            + $"[Table(\"tags\")] public sealed class Tag : Base {{ {onOverride} public override Guid Code {{ get => base.Code; "
            + "set => base.Code = value; } [Key] public Guid Id { get; set; } }" + TagRow);

        Assert.Empty(result.Diagnostics);
        Assert.Empty(result.CompileErrors);
        Assert.Contains(".Link(\"Tags\", \"row_tags\", \"row_id\", \"tag_id\", \"tags\", \"id\",", result.Flat());
    }

    [Theory(DisplayName = "AC-262-02 a get-only override of a key that [NotAColumn] excludes up the chain is not a lost key")]
    [InlineData("Z01", "public abstract class Base { [Key] public virtual Guid Code { get; set; } } "
        + "public abstract class Mid : Base { [NotAColumn] public override Guid Code { get => base.Code; set => base.Code = value; } } "
        + "[Table(\"tags\")] public sealed class Tag : Mid { [Key] public Guid Id { get; set; } "
        + "public override Guid Code => base.Code; }")]
    [InlineData("Z02", "public abstract class Base { [Key] [NotAColumn] public virtual Guid Code { get; set; } } "
        + "[Table(\"tags\")] public sealed class Tag : Base { [Key] public Guid Id { get; set; } "
        + "public override Guid Code => base.Code; }")]
    public void A_get_only_override_of_an_excluded_key_is_not_refused(string shape, string source)
    {
        var result = Generate.Run(source);

        // The exclusion is inherited by the get-only override, so the property is not a key the generator lost: neither
        // the lost-key refusal nor the several-keys one applies, Code is not mapped, and the own Id is the key.
        Assert.True(result.Diagnostics.IsEmpty, shape + ": " + string.Join(", ", result.Ids));
        Assert.DoesNotContain("ORMLITE023", result.Ids);
        Assert.DoesNotContain("ORMLITE022", result.Ids);
        Assert.Empty(result.CompileErrors);
        Assert.DoesNotContain(".Property(\"Code\"", result.Flat());
        Assert.Contains(".Property(\"Id\", \"id\", Nodes.ColumnType.Uuid, false, true)", result.Flat());
    }

    [Fact(DisplayName = "AC-262-02 a link to an entity whose key and Id are both left out targets the default id")]
    public void A_link_to_an_entity_without_a_mapped_key_targets_the_default_id()
    {
        var result = Generate.Run(
            KeyedBase
            + "[Table(\"tags\")] public sealed class Tag : Base { [NotAColumn] public override Guid Code { get => base.Code; "
            + "set => base.Code = value; } [NotAColumn, Column(\"legacy_id\")] public long Id { get; set; } public string Name { get; set; } = \"\"; }"
            + TagRow);

        Assert.Empty(result.CompileErrors);
        Assert.Contains(".Link(\"Tags\", \"row_tags\", \"row_id\", \"tag_id\", \"tags\", \"id\",", result.Flat());
    }

    [Fact(DisplayName = "AC-262-02 an entity of a referenced assembly whose inherited key is left out is not a composite key")]
    public void An_excluded_key_of_a_referenced_entity_is_not_a_second_key()
    {
        var library = Generate.Library(
            KeyedBase + "[Table(\"tags\")] public sealed class Tag : Base { [NotAColumn] public override Guid Code "
            + "{ get => base.Code; set => base.Code = value; } [Key] public Guid Id { get; set; } }");

        var result = Generate.Run(
            "[Table(\"rows\")] public sealed class Row { [Key] public Guid Id { get; set; } "
            + "[ManyToMany(\"row_tags\", \"row_id\", \"tag_id\")] public System.Collections.Generic.List<Library.Tag> Tags "
            + "{ get; set; } = new(); }", library);

        // The entity is not built by this compilation, so its repository is missing from the fixture (a compile error
        // that the other external-entity tests accept too); what counts is the key the link targets and the refusal.
        Assert.DoesNotContain(result.Diagnostics, d => d.Id == "ORMLITE026");
        Assert.Contains(".Link(\"Tags\", \"row_tags\", \"row_id\", \"tag_id\", \"tags\", \"id\",", result.Flat());
    }

    [Fact(DisplayName = "AC-262-02 a family variant that only overrides a root property carrying [Index] declares no index of its own")]
    public void A_variant_overriding_an_indexed_root_property_is_accepted()
    {
        string Family(string label) =>
            "[SingleTable(\"shapes\", \"kind\")] public abstract class Shape { [Key] public long Id { get; set; } "
            + "[Index(Name = \"ix_shapes_label\")] public virtual string Label { get; set; } = \"\"; } "
            + $"[Variant(\"circle\")] public sealed class Circle : Shape {{ {label} public double Radius {{ get; set; }} }}";

        var overriding = Generate.Run(Family("public override string Label { get; set; } = \"\";"));
        var control = Generate.Run(Family(""));

        Assert.Empty(overriding.Diagnostics);
        Assert.Empty(overriding.CompileErrors);
        // The root's index is written exactly as often as when the variant leaves the property alone.
        Assert.Equal(System.Text.RegularExpressions.Regex.Count(control.Text, "ix_shapes_label"),
            System.Text.RegularExpressions.Regex.Count(overriding.Text, "ix_shapes_label"));
    }

    private static string ExternalModel(string onBase, string onModel) =>
        "public abstract class Base { " + onBase + " public virtual string Payload { get; set; } = \"\"; } "
        + "public sealed class Model : Base { public Guid Id { get; set; } " + onModel
        + " public override string Payload { get; set; } = \"\"; } "
        + "[ExternalMapping(typeof(Model), \"models\")] [ExternalColumn(\"Id\", \"id\", Key = true)] "
        + "[ExternalColumn(\"Payload\", \"payload\")] public static partial class ModelMapping { }";

    [Theory(DisplayName = "AC-262-02 an ORM attribute a model of [ExternalMapping] inherits through an override is refused like one it declares")]
    [InlineData("[NotAColumn]", "")]
    [InlineData("[Column(\"base_payload\")]", "")]
    [InlineData("[Index(Name = \"ix_models_payload\")]", "")]
    [InlineData("", "[NotAColumn]")]
    public void An_inherited_orm_attribute_on_an_external_model_is_refused(string onBase, string onModel)
    {
        var result = Generate.Run(ExternalModel(onBase, onModel));

        Assert.Empty(result.CompileErrors);
        Assert.Contains("ORMLITE053", result.Ids);
    }

    [Fact(DisplayName = "AC-262-02 an external model whose base carries no ORM attribute maps the overriding property as before")]
    public void An_external_model_overriding_a_plain_base_property_is_mapped()
    {
        var result = Generate.Run(ExternalModel("", ""));

        Assert.Empty(result.Diagnostics);
        Assert.Empty(result.CompileErrors);
        Assert.Contains("\"payload\"", result.Flat());
    }

    private static string EmbeddedLeaf(string onBase, string onLeaf) =>
        "public abstract class Base { " + onBase + " public virtual string Code { get; set; } = \"\"; } "
        + "public sealed class Details : Base { " + onLeaf + " public override string Code { get; set; } = \"\"; } "
        + "[Table(\"rows\")] public sealed class Row { [Key] public Guid Id { get; set; } "
        + "[Embedded(\"details\")] public Details Details { get; set; } = new(); }";

    [Theory(DisplayName = "AC-262-02 an [Index] an embedded leaf inherits through an override is refused like one it declares (ORMLITE054)")]
    [InlineData("[Index]", "")]
    [InlineData("", "[Index]")]
    public void An_inherited_index_on_an_embedded_leaf_is_refused(string onBase, string onLeaf)
    {
        var result = Generate.Run(EmbeddedLeaf(onBase, onLeaf));

        Assert.Empty(result.CompileErrors);
        Assert.Contains("ORMLITE054", result.Ids);
    }

    [Fact(DisplayName = "AC-262-02 an embedded leaf that overrides a plain leaf is accepted")]
    public void An_embedded_leaf_overriding_a_plain_leaf_is_accepted()
    {
        var result = Generate.Run(EmbeddedLeaf("", ""));

        Assert.Empty(result.Diagnostics);
        Assert.Empty(result.CompileErrors);
    }
}
