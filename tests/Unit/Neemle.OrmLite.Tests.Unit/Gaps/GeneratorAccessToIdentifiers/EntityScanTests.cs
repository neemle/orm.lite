namespace Neemle.OrmLite.Tests.Unit.Gaps.GeneratorAccessToIdentifiers;

public sealed class EntityScanTests
{
    [Fact(DisplayName = "a link takes the table, key column and key type of its target, by default where the target states none")]
    public void A_link_reads_its_target()
    {
        var run = Slice.Generate(Slice.Usings + """
            [Table("posts")] public class Post
            {
                public System.Guid Id { get; set; }
                [ManyToMany("post_tags", "post_id", "tag_id")]
                public System.Collections.Generic.List<TagItem> Tags { get; set; } = new();
                [ManyToMany("post_counters", "post_id", "counter_id")]
                public System.Collections.Generic.List<Counter> Counters { get; set; } = new();
            }
            [Table(null!)] public class TagItem { public System.Guid Code { get; set; } }
            [Table("counters")] public class Counter { public long Id { get; set; } }
            """);

        Slice.Same([], run.Diagnostics);
        Slice.InOrder(
            [
                Slice.Call("PostOrm", "Link(\"Tags\", \"post_tags\", \"post_id\", \"tag_id\", \"tag_item\", \"id\", null, true)"),
                Slice.Call("PostOrm", "Link(\"Counters\", \"post_counters\", \"post_id\", \"counter_id\", \"counters\", \"id\", null, true)"),
            ],
            run.Calls("Link"));
        var guid = Slice.Flat("global::System.Guid");
        Slice.InOrder(
            ["AddTagAsync " + guid, "RemoveTagAsync " + guid, "AddCounterAsync long", "RemoveCounterAsync long"],
            run.Methods("PostOrm")
                .Where(m => m.ParameterList.Parameters is [_, _, _, { Identifier.Text: "otherId" }])
                .Select(m => m.Identifier.Text + " " + Slice.Flat(m.ParameterList.Parameters[3].Type!)));
    }

    [Fact(DisplayName = "a link written with null names is refused by its constraint, not built")]
    public void Null_link_names_are_invalid()
    {
        const string source = Slice.Usings + """
            [Table("posts")] public class Post
            {
                public System.Guid Id { get; set; }
                [ManyToMany(null!, null!, null!)]
                [LinkForeignKey(LinkForeignKeyEnd.Source, "fk_posts_tags", ReferentialAction.Cascade)]
                public System.Collections.Generic.List<Tag> Tags { get; set; } = new();
            }
            [Table("tags")] public class Tag { public System.Guid Id { get; set; } }
            """;

        var run = Slice.Generate(source);

        var entity = Slice.At(source, "class ", "Post");
        Slice.Same(
            [
                Invalid(entity, "<schema>", "InvalidName"),
                Invalid(entity, "<schema>", "UnmappedColumn"),
                Invalid(
                    Slice.At(source, "[", "LinkForeignKey(LinkForeignKeyEnd.Source, \"fk_posts_tags\", ReferentialAction.Cascade)"),
                    "Tags", "InvalidName"),
            ],
            run.Diagnostics);
        Slice.InOrder([], run.Calls("LinkForeignKey"));
    }

    [Fact(DisplayName = "an unresolved document column is left to the compiler and an array with an inverse key is unmapped")]
    public void Members_without_a_column_type()
    {
        const string source = Slice.Usings + """
            [Table("docs")] public class Doc
            {
                public System.Guid Id { get; set; }
                [JsonColumn] public Missing Body { get; set; } = null!;
                [Reference("Id")] public int[] Parts { get; set; } = new int[0];
            }
            """;

        var run = Slice.Generate(Slice.Compilation(source), inputErrors: ["CS0246"]);

        Slice.Same(
            [
                Slice.Error(
                    Slice.At(source, "int[] ", "Parts"), "ORMLITE001",
                    "Orm.Lite has no column mapping for property 'Doc.Parts' of type 'int[]'. Use a supported type "
                    + "(string, int, long, bool, double, decimal, Guid, DateTime, DateOnly or an enum, each also "
                    + "nullable), type the property as Neemle.OrmLite.Jsonb to store it as a jsonb column, or mark it "
                    + "[NotAColumn] to leave it out. The generator no longer falls back to a text column, so this "
                    + "property is not emitted."),
            ],
            run.Diagnostics);
        Slice.InOrder(
            [Slice.Call("DocOrm", "Property(\"Id\", \"id\", Nodes.ColumnType.Uuid, false, true)")],
            run.Calls("Property"));
    }

    [Fact(DisplayName = "an externally mapped Id is a key only where the mapping says so")]
    public void An_external_id_is_no_key_by_its_name()
    {
        var run = Slice.Generate(Slice.Usings + """
            [ExternalMapping(typeof(Loose), "loose")]
            [ExternalColumn("Id", "id")] [ExternalColumn("Name", "name")]
            public static partial class LooseMap { }
            [ExternalMapping(typeof(Keyed), "keyed")]
            [ExternalColumn("Id", "id", Key = true)]
            public static partial class KeyedMap { }
            public class Loose { public System.Guid Id { get; set; } public string Name { get; set; } = ""; public int Extra { get; set; } }
            public class Keyed { public System.Guid Id { get; set; } }
            """);

        Slice.Same([], run.Diagnostics);
        Slice.Same(
            [
                Slice.Call("LooseOrm", "Property(\"Id\", \"id\", Nodes.ColumnType.Uuid, false, false)"),
                Slice.Call("LooseOrm", "Property(\"Name\", \"name\", Nodes.ColumnType.Text, false, false)"),
                Slice.Call("KeyedOrm", "Property(\"Id\", \"id\", Nodes.ColumnType.Uuid, false, true)"),
            ],
            run.Calls("Property"));
    }

    private static string Invalid(string at, string navigation, string reason) => Slice.Error(
        at, "ORMLITE035",
        "Foreign key on 'posts." + navigation + "': " + reason + ". The generated schema baseline is withheld.");
}
