namespace Neemle.OrmLite.Tests.Unit.WriteModel;

/// <summary>ORML-119 AC-119-04: a composite key takes part in no relation, and the refusal is a clear diagnostic.</summary>
public sealed class CompositeRelationRefusalTests
{
    private const string Pair = """
        [Table("pairs")]
        public class Pair
        {
            [Key(Order = 1)] public Guid LeftId { get; set; }
            [Key(Order = 2)] public Guid RightId { get; set; }
            public int Weight { get; set; }
        }
        """;

    private const string Tag = "[Table(\"tags\")] public class Tag { [Key] public Guid Id { get; set; } public string Label { get; set; } = \"\"; }";

    private static void Refused(string source, string entity, string nav, string composite)
    {
        var result = Generate.Run(source);

        var refusal = Assert.Single(result.Diagnostics, d => d.Id == "ORMLITE026");
        Assert.Contains("'" + entity + "." + nav + "'", refusal.GetMessage());
        Assert.Contains("'" + composite + "' has a composite key", refusal.GetMessage());
        Assert.DoesNotContain("Load" + nav + "Async", result.Text);
    }

    [Fact(DisplayName = "AC-119-04 a navigation TO a composite entity is refused")]
    public void Relation_to_a_composite_target() => Refused(Pair + """
        [Table("notes")] public class Note { [Key] public Guid Id { get; set; } public Guid PairId { get; set; } public Pair? Pair { get; set; } }
        """, "Note", "Pair", "Pair");

    [Fact(DisplayName = "AC-119-04 a navigation FROM a composite entity is refused")]
    public void Relation_from_a_composite_owner() => Refused("""
        [Table("pairs")]
        public class Pair
        {
            [Key(Order = 1)] public Guid LeftId { get; set; }
            [Key(Order = 2)] public Guid RightId { get; set; }
            public Guid TagId { get; set; }
            public Tag? Tag { get; set; }
        }
        """ + Tag, "Pair", "Tag", "Pair");

    [Fact(DisplayName = "AC-119-04 a collection on a composite parent is refused")]
    public void Collection_on_a_composite_parent() => Refused("""
        [Table("pairs")]
        public class Pair
        {
            [Key(Order = 1)] public Guid LeftId { get; set; }
            [Key(Order = 2)] public Guid RightId { get; set; }
            public System.Collections.Generic.List<Part> Parts { get; set; } = new();
        }
        [Table("parts")] public class Part { [Key] public Guid Id { get; set; } public Guid PairId { get; set; } }
        """, "Pair", "Parts", "Pair");

    [Fact(DisplayName = "AC-119-04 a collection of composite children is refused")]
    public void Collection_of_composite_children() => Refused("""
        [Table("authors")]
        public class Author { [Key] public Guid Id { get; set; } public System.Collections.Generic.List<Pair> Pairs { get; set; } = new(); }
        [Table("pairs")]
        public class Pair
        {
            [Key(Order = 1)] public Guid LeftId { get; set; }
            [Key(Order = 2)] public Guid RightId { get; set; }
            public Guid AuthorId { get; set; }
        }
        """, "Author", "Pairs", "Pair");

    [Fact(DisplayName = "AC-119-04 a many-to-many on a composite entity is refused")]
    public void Link_on_a_composite_entity() => Refused("""
        [Table("pairs")]
        public class Pair
        {
            [Key(Order = 1)] public Guid LeftId { get; set; }
            [Key(Order = 2)] public Guid RightId { get; set; }
            [ManyToMany("pair_tags", "pair_id", "tag_id")]
            public System.Collections.Generic.List<Tag> Tags { get; set; } = new();
        }
        """ + Tag, "Pair", "Tags", "Pair");

    [Fact(DisplayName = "AC-119-04 a many-to-many towards a composite entity is refused")]
    public void Link_towards_a_composite_entity() => Refused(Pair + """
        [Table("authors")]
        public class Author
        {
            [Key] public Guid Id { get; set; }
            [ManyToMany("author_pairs", "author_id", "pair_id")]
            public System.Collections.Generic.List<Pair> Pairs { get; set; } = new();
        }
        """, "Author", "Pairs", "Pair");

    [Fact(DisplayName = "AC-119-04 a [ForeignKey] towards a composite entity is refused as UnsupportedKey")]
    public void Foreign_key_towards_a_composite_entity()
    {
        var result = Generate.Run(Pair + """
            [Table("notes")]
            public class Note
            {
                [Key] public Guid Id { get; set; }
                public Guid PairId { get; set; }
                [Reference(nameof(PairId))]
                [ForeignKey("fk_note_pair", Neemle.OrmLite.Nodes.ReferentialAction.Cascade)]
                public Pair? Pair { get; set; }
            }
            """);

        Assert.Contains(result.Diagnostics, d => d.GetMessage().Contains("UnsupportedKey", StringComparison.Ordinal));
    }

    [Fact(DisplayName = "AC-119-04 a composite entity beside an ordinary foreign key pair is not refused")]
    public void A_composite_entity_lives_beside_foreign_keys()
    {
        var result = Generate.Run(Pair + Tag + """
            [Table("notes")]
            public class Note
            {
                [Key] public Guid Id { get; set; }
                public Guid TagId { get; set; }
                [Reference(nameof(TagId))]
                [ForeignKey("fk_note_tag", Neemle.OrmLite.Nodes.ReferentialAction.Cascade)]
                public Tag? Tag { get; set; }
            }
            """);

        Assert.Empty(result.Diagnostics);
        Assert.Empty(result.CompileErrors);
    }

    [Fact(DisplayName = "AC-119-04 a many-to-many towards an entity of another assembly is not refused as composite")]
    public void Link_towards_an_external_entity()
    {
        var library = Generate.Library("[Table(\"tags\")] public class Tag { [Key] public Guid Id { get; set; } }");

        var result = Generate.Run("""
            [Table("authors")]
            public class Author
            {
                [Key] public Guid Id { get; set; }
                [ManyToMany("author_tags", "author_id", "tag_id")]
                public System.Collections.Generic.List<Library.Tag> Tags { get; set; } = new();
            }
            """, library);

        Assert.DoesNotContain("ORMLITE026", result.Ids);
    }

    [Fact(DisplayName = "AC-119-05 several unordered keys beside a foreign key pair keep UnsupportedKey")]
    public void Unordered_keys_beside_a_foreign_key_stay_refused()
    {
        var result = Generate.Run(Tag + """
            [Table("twins")] public class Twin { [Key] public Guid A { get; set; } [Key] public Guid B { get; set; } }
            [Table("notes")]
            public class Note
            {
                [Key] public Guid Id { get; set; }
                public Guid TagId { get; set; }
                [Reference(nameof(TagId))]
                [ForeignKey("fk_note_tag", Neemle.OrmLite.Nodes.ReferentialAction.Cascade)]
                public Tag? Tag { get; set; }
            }
            """);

        Assert.Contains(result.Diagnostics, d => d.GetMessage().Contains("UnsupportedKey", StringComparison.Ordinal));
    }

    [Fact(DisplayName = "AC-119-04 an ordinary collection keeps its loader")]
    public void An_ordinary_collection_keeps_its_loader()
    {
        var result = Generate.Run("""
            [Table("authors")] public class Author { [Key] public Guid Id { get; set; } public System.Collections.Generic.List<Book> Books { get; set; } = new(); }
            [Table("books")] public class Book { [Key] public Guid Id { get; set; } public Guid AuthorId { get; set; } }
            """);

        Assert.Empty(result.Diagnostics);
        Assert.Contains("LoadBooksAsync", result.Text);
    }

    [Fact(DisplayName = "AC-119-05 a many-to-many on a keyless entity keeps its old refusal, on unordered keys its old silence")]
    public void Links_keep_their_old_rules()
    {
        var keyless = Generate.Run(Tag + """
            [Table("bags")] public class Bag { public string Name { get; set; } = ""; [ManyToMany("bag_tags", "bag_id", "tag_id")] public System.Collections.Generic.List<Tag> Tags { get; set; } = new(); }
            """);
        var unordered = Generate.Run(Tag + """
            [Table("twins")] public class Twin { [Key] public Guid A { get; set; } [Key] public Guid B { get; set; } [ManyToMany("twin_tags", "twin_id", "tag_id")] public System.Collections.Generic.List<Tag> Tags { get; set; } = new(); }
            """);

        Assert.Contains("has no key property", keyless.Single("ORMLITE026").GetMessage());
        Assert.DoesNotContain("ORMLITE026", unordered.Ids);
    }

    [Fact(DisplayName = "AC-119-04 an ordinary relation between two scalar entities keeps its loader")]
    public void Scalar_relations_keep_their_loaders()
    {
        var result = Generate.Run(Tag + """
            [Table("notes")] public class Note { [Key] public Guid Id { get; set; } public Guid TagId { get; set; } public Tag? Tag { get; set; } }
            """);

        Assert.Empty(result.Diagnostics);
        Assert.Contains("LoadTagAsync", result.Text);
    }
}
