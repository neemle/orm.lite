using static Neemle.OrmLite.Tests.Unit.Gaps.GeneratorAccessToIdentifiers.ForeignKeyFixture;

namespace Neemle.OrmLite.Tests.Unit.Gaps.GeneratorAccessToIdentifiers;

// ORMLITE035 on a link declaration (ORML-341 slice 3).
public sealed class ForeignKeyLinkTests
{
    private const string Links = """
        [Table("posts")] public class Post
        {
            public System.Guid Id { get; set; }
            public string Title { get; set; } = "";
            [ManyToMany("post_tags", "post_id", "tag_id")]
            [LinkForeignKey(LinkForeignKeyEnd.Source, "fk_post_tags_post", ReferentialAction.Cascade)]
            public System.Collections.Generic.List<Tag> Tags { get; set; } = new();
        }
        [Table("tags")] public class Tag { public global::System.Guid Id { get; set; } }
        """;

    private const string Attribute =
        "LinkForeignKey(LinkForeignKeyEnd.Source, \"fk_post_tags_post\", ReferentialAction.Cascade)";

    private static readonly string[] Keys =
        [LinkKey("PostOrm", "Tags", "Source", "fk_post_tags_post", "Cascade")];

    [Theory(DisplayName = "an unknown end or a key that is no Guid on either side is an unsupported link")]
    [InlineData("LinkForeignKeyEnd.Source", "(LinkForeignKeyEnd)2")]
    [InlineData("public System.Guid Id", "public int Id")]
    [InlineData("public global::System.Guid Id", "public int Id")]
    public void Unsupported_links(string find, string replacement) => OneChange(
        Links, Keys, find, replacement,
        source => [Refused(source, "UnsupportedLink")]);

    [Fact(DisplayName = "a join table that has an entity of its own takes no link constraint")]
    public void A_mapped_join_table_is_unsupported() => OneChange(
        Links, Keys, "[Table(\"tags\")]",
        "[Table(\"post_tags\")] public class PostTag { public System.Guid Id { get; set; } } [Table(\"tags\")]",
        source => [Refused(source, "UnsupportedLink")]);

    [Fact(DisplayName = "an entity that maps the join table in another case refuses the link and the schema")]
    public void A_join_table_in_another_case_is_unsupported() => OneChange(
        Links, Keys, "[Table(\"tags\")]",
        "[Table(\"POST_TAGS\")] public class PostTag { public System.Guid Id { get; set; } } [Table(\"tags\")]",
        source =>
        [
            Invalid(PostAt(source), "posts", "<schema>", "UnsupportedLink"),
            Refused(source, "UnsupportedLink"),
        ]);

    [Theory(DisplayName = "a blank join table or key column is refused on the join and on the constraint")]
    [InlineData("\"post_tags\"")]
    [InlineData("\"post_id\"")]
    [InlineData("\"tag_id\"")]
    public void Blank_join_names(string name) => OneChange(
        Links, Keys, name, "\" \"",
        source =>
        [
            Invalid(PostAt(source), "posts", "<schema>", "InvalidName"),
            Refused(source, "InvalidName"),
        ]);

    [Fact(DisplayName = "a link written with null names is refused on the join and on its constraint")]
    public void Null_join_names() => OneChange(
        Links, Keys, "\"post_tags\", \"post_id\", \"tag_id\"", "null!, null!, null!",
        source =>
        [
            Invalid(PostAt(source), "posts", "<schema>", "InvalidName"),
            Invalid(PostAt(source), "posts", "<schema>", "UnmappedColumn"),
            Refused(source, "InvalidName"),
        ]);

    [Fact(DisplayName = "one column for both ends is refused on the join")]
    public void The_two_columns_differ() => OneChange(
        Links, Keys, "\"post_id\"", "\"TAG_ID\"",
        source => [Invalid(PostAt(source), "posts", "<schema>", "UnmappedColumn")]);

    [Fact(DisplayName = "a link key cannot be set to null")]
    public void A_link_takes_no_set_null() => OneChange(
        Links, Keys, "ReferentialAction.Cascade", "ReferentialAction.SetNull",
        source =>
        [
            Invalid(
                Slice.At(source, "[", Attribute.Replace("Cascade", "SetNull", StringComparison.Ordinal)),
                "posts", "Tags", "NonNullableSetNull"),
        ]);

    [Fact(DisplayName = "a link of an entity to itself is a dependency cycle")]
    public void A_self_link_is_a_cycle() => OneChange(
        Links, Keys, "List<Tag>", "List<Post>",
        source => [Refused(source, "DependencyCycle")]);

    [Fact(DisplayName = "a link constraint on a plain column is no relation")]
    public void A_column_is_no_link() => OneChange(
        Links, Keys, "public string Title",
        "[LinkForeignKey(LinkForeignKeyEnd.Source, \"fk_title\", ReferentialAction.Cascade)] public string Title",
        source =>
        [
            Invalid(
                Slice.At(source, "[", "LinkForeignKey(LinkForeignKeyEnd.Source, \"fk_title\", ReferentialAction.Cascade)"),
                "posts", "Title", "UnknownRelation"),
        ]);

    [Fact(DisplayName = "a link to a table this build does not manage is an unmanaged endpoint")]
    public void The_other_end_is_managed() => OneChange(
        Links, Keys, "[Table(\"tags\")]", "[Table(\"tags\", Managed = false)]",
        source => [Refused(source, "UnmanagedEndpoint")]);

    [Fact(DisplayName = "an owner without a key has no key for a link")]
    public void The_owner_has_a_key() => OneChange(
        Links, Keys, "public System.Guid Id", "public System.Guid Code",
        source =>
        [
            Refused(source, "UnsupportedKey"),
            NotLoadable(
                PostAt(source), "Post", "Tags",
                "'Post' has no key property, so the link table cannot be addressed by its key"),
        ]);

    [Fact(DisplayName = "a target without a key has no key for a link")]
    public void The_target_has_a_key() => OneChange(
        Links, Keys, "public global::System.Guid Id", "public global::System.Guid Code",
        source => [Refused(source, "UnsupportedKey")]);

    [Fact(DisplayName = "the two sides of one join name the same two columns")]
    public void Both_sides_of_a_join_agree()
    {
        const string extra = """
            [Table("posts")] public class Post
            {
                public System.Guid Id { get; set; }
                [ManyToMany("post_tags", "post_id", "tag_id")]
                [LinkForeignKey(LinkForeignKeyEnd.Target, "fk_post_tags_tag", ReferentialAction.Restrict)]
                public System.Collections.Generic.List<Tag> Tags { get; set; } = new();
            }
            [Table("tags")] public class Tag
            {
                public System.Guid Id { get; set; }
                [ManyToMany("post_tags", "tag_id", "post_id")]
                public System.Collections.Generic.List<Post> Posts { get; set; } = new();
            }
            """;

        OneChange(
            extra, [LinkKey("PostOrm", "Tags", "Target", "fk_post_tags_tag", "Restrict")],
            "\"tag_id\", \"post_id\"", "\"tag_id\", \"other_id\"",
            source => [Invalid(Slice.At(source, "(\"tags\")] public class ", "Tag"), "tags", "<schema>", "UnsupportedLink")]);
    }

    private static string PostAt(string source) => Slice.At(source, "(\"posts\")] public class ", "Post");

    private static string Refused(string source, string reason)
    {
        var start = source.IndexOf("[LinkForeignKey(", StringComparison.Ordinal) + 1;
        var length = source.IndexOf(")]", start, StringComparison.Ordinal) + 1 - start;
        return Invalid(Slice.At(source, "[", source.Substring(start, length)), "posts", "Tags", reason);
    }
}
