using Microsoft.CodeAnalysis;
using static Neemle.OrmLite.Tests.Unit.Gaps.GeneratorAccessToIdentifiers.ForeignKeyFixture;

namespace Neemle.OrmLite.Tests.Unit.Gaps.GeneratorAccessToIdentifiers;

// What the generator reads from a foreign key attribute that is not written in this compilation, or not written whole.
public sealed class ForeignKeyAttributeTests
{
    private const string Reference = """
        [Table("extras")] public class Extra
        {
            public System.Guid Id { get; set; }
            public System.Guid OtherId { get; set; }
            [ForeignKey("fk_extras_other", ReferentialAction.Restrict)]
            public Parent Other { get; set; } = null!;
        }
        """;

    private const string ReferenceAttribute = "ForeignKey(\"fk_extras_other\", ReferentialAction.Restrict)";

    private const string Link = """
        [Table("posts")] public class Post
        {
            public System.Guid Id { get; set; }
            [ManyToMany("post_tags", "post_id", "tag_id")]
            [LinkForeignKey(LinkForeignKeyEnd.Source, "fk_post_tags_post", ReferentialAction.Cascade)]
            public System.Collections.Generic.List<Tag> Tags { get; set; } = new();
        }
        [Table("tags")] public class Tag { public System.Guid Id { get; set; } }
        """;

    private const string LinkAttribute =
        "LinkForeignKey(LinkForeignKeyEnd.Source, \"fk_post_tags_post\", ReferentialAction.Cascade)";

    [Fact(DisplayName = "a declaration inherited from a referenced class is judged, with no place in this compilation")]
    public void A_referenced_declaration_has_no_location()
    {
        const string source = Base
            + "[Table(\"derived\")] public class Derived : Library.Base { public System.Guid Id { get; set; } }";

        var without = Slice.Generate(source, Library(""));
        var with = Slice.Generate(source, Library("[ForeignKey(\"fk_library\", ReferentialAction.Cascade)] "));

        Slice.Same([], without.Diagnostics);
        Slice.Same([Retained], without.Calls("ForeignKey", "LinkForeignKey"));
        Assert.True(without.Declares("FixtureSchema"));
        Refuses(with, [Invalid(Slice.Nowhere, "derived", "Loose", "UnknownRelation")]);
    }

    // An attribute the compiler cannot bind hands over no arguments at all, so its name is the first thing missing.
    [Theory(DisplayName = "a null name or an attribute that does not bind is refused on a reference")]
    [InlineData("ForeignKey(null!, ReferentialAction.Restrict)", null)]
    [InlineData("ForeignKey(\"fk_short\")", "CS7036")]
    [InlineData("ForeignKey(\"fk_broken\", Nothing)", "CS0103")]
    public void A_broken_reference_attribute_is_refused(string attribute, string? error) => OneBrokenChange(
        Reference, [Key("ExtraOrm", "fk_extras_other", "other_id", "parents", "Restrict")], ReferenceAttribute,
        attribute, error,
        source => [Invalid(Slice.At(source, "[", attribute), "extras", "Other", "InvalidName")]);

    [Theory(DisplayName = "a null name or an attribute that does not bind is refused on a link")]
    [InlineData("LinkForeignKey(LinkForeignKeyEnd.Source, null!, ReferentialAction.Cascade)", null)]
    [InlineData("LinkForeignKey(LinkForeignKeyEnd.Source)", "CS7036")]
    public void A_broken_link_attribute_is_refused(string attribute, string? error) => OneBrokenChange(
        Link, [LinkKey("PostOrm", "Tags", "Source", "fk_post_tags_post", "Cascade")], LinkAttribute, attribute, error,
        source => [Invalid(Slice.At(source, "[", attribute), "posts", "Tags", "InvalidName")]);

    private static MetadataReference Library(string declaration)
    {
        var library = Slice.Compilation(
            "using Neemle.OrmLite;\nusing Neemle.OrmLite.Nodes;\nnamespace Library;\npublic class Base { "
            + declaration + "public System.Guid Loose { get; set; } }",
            assembly: "Library");
        using var image = new MemoryStream();
        var emitted = library.Emit(image);
        Assert.True(emitted.Success, string.Join("\n", emitted.Diagnostics));
        return MetadataReference.CreateFromImage(image.ToArray());
    }
}
