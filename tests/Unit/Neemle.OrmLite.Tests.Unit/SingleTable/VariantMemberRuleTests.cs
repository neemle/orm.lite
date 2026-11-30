using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Tests.Unit.Mapping;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.SingleTable;

// The closed rules of a single-table family (ORML-123, TL ruling 901ddc0f): a variant only adds members (ORMLITE055),
// the family's columns, calculated read aliases and discriminator share one name space (ORMLITE052), and a variant's
// bulk insert sizes its chunks by the columns it binds, its discriminator included.
public sealed class VariantMemberRuleTests
{
    [Fact(DisplayName = "a variant that adds properties and fields of new names, or overrides a root property, builds without a diagnostic")]
    public void Variants_that_only_add_members_build()
    {
        var run = MappingGenerator.Run("""
            public abstract class Stamped { public DateTime Created { get; set; } }
            [SingleTable("f", "kind")] public abstract class R : Stamped
            {
                public Guid Id { get; set; }
                public string Text { get; set; } = "";
                public abstract string Name { get; set; }
                protected int seen;
            }
            [Variant("a")] public sealed class A : R
            {
                public override string Name { get; set; } = "";
                public int Extra { get; set; }
                private int count;
                public int Count() => count + seen;
            }
            [Variant("b")] public sealed class B : R
            {
                public override string Name { get; set; } = "";
                public static string Text2 = "";
            }
            """);
        var assembly = run.Load();

        Assert.Empty(run.Diagnostics);
        Assert.Equal(["created", "id", "text", "name", "extra", "kind"], new GeneratedApi(assembly, "A").Descriptor.ColumnNames);
    }

    private const string Message = "declares '{0}' again, which its root 'R' already maps or declares. A variant only adds "
        + "members of its own: remove '{0}' from the variant, or give it another name.";

    [Theory(DisplayName = "a variant member that takes a name its root's chain already has, by `new` or as a field, is generator error ORMLITE055")]
    [InlineData("public sealed class A : R { public new string Text = \"\"; }", "Text")]
    [InlineData("public sealed class A : R { public new int Total { get; set; } }", "Total")]
    [InlineData("public sealed class A : R { protected new int total; }", "total")]
    [InlineData("public sealed class A : R { public new string Note { get; set; } = \"\"; }", "Note")]
    [InlineData("public sealed class A : R { public new DateTime Created { get; set; } }", "Created")]
    [InlineData("public sealed class A : R { public new string Low { get; set; } = \"\"; }", "Low")]
    public void Variants_that_declare_a_root_name_again_are_errors(string variant, string member)
    {
        var run = MappingGenerator.Run("""
            public abstract class Stamped { public DateTime Created { get; set; } }
            [SingleTable("f", "kind")] public abstract class R : Stamped
            {
                public Guid Id { get; set; }
                public string Text { get; set; } = "";
                [NotAColumn] public string Note { get; set; } = "";
                [CalculatedLower(nameof(Text))] public string Low { get; set; } = "";
                public int Total;
                protected int total;
            }
            [Variant("a")]
            """ + variant);

        var error = Assert.Single(run.Diagnostics, d => d.Id == "ORMLITE055");
        Assert.Equal(Microsoft.CodeAnalysis.DiagnosticSeverity.Error, error.Severity);
        Assert.Equal("'A' is part of a single-table family and " + string.Format(Message, member), error.GetMessage());
    }

    [Theory(DisplayName = "a calculated read alias of the root shares the family's one name space with its columns and its discriminator: a clash is ORMLITE052")]
    [InlineData("[Column(\"code\")]", "public string Code { get; set; } = \"\";", "column 'code' more than once")]
    [InlineData("[Column(\"KIND\")]", "", "column 'KIND' more than once")]
    public void Calculated_aliases_share_the_family_name_space(string alias, string variantMember, string reason)
    {
        var run = MappingGenerator.Run("""
            [SingleTable("f", "kind")] public abstract class R
            {
                public Guid Id { get; set; }
                public string Text { get; set; } = "";
                [CalculatedLower(nameof(Text))]
            """ + alias + """
             public string Low { get; set; } = "";
            }
            [Variant("a")] public sealed class A : R {
            """ + variantMember + " }");

        var error = Assert.Single(run.Diagnostics, d => d.Id == "ORMLITE052");
        Assert.Equal(Microsoft.CodeAnalysis.DiagnosticSeverity.Error, error.Severity);
        Assert.Contains(reason + " across its root, its variants, its calculated fields' read aliases and its discriminator",
            error.GetMessage());
    }

    [Fact(DisplayName = "a root calculated alias that repeats a root column is one ORMLITE052 for the family, with no ORMLITE023")]
    public void Calculated_alias_clashes_are_judged_once_by_the_family()
    {
        var run = MappingGenerator.Run("""
            [SingleTable("f", "kind")] public abstract class R
            {
                public Guid Id { get; set; }
                [Column("text")] public string Text { get; set; } = "";
                [CalculatedLower(nameof(Text)), Column("TEXT")] public string Low { get; set; } = "";
            }
            [Variant("a")] public sealed class A : R { }
            """);

        var error = Assert.Single(run.Diagnostics);
        Assert.Equal("ORMLITE052", error.Id);
        Assert.Contains("maps column 'text' more than once across its root, its variants, its calculated fields' read "
            + "aliases and its discriminator", error.GetMessage());
    }

    [Theory(DisplayName = "an ordinary entity keeps ORMLITE023 for a calculated alias that is empty or repeats a column or an alias")]
    [InlineData("[Column(\"text\")] public string Text { get; set; } = \"\"; [CalculatedLower(nameof(Text)), Column(\"TEXT\")] public string Low { get; set; } = \"\";")]
    [InlineData("public string Text { get; set; } = \"\"; [CalculatedLower(nameof(Text)), Column(\"low\")] public string Low { get; set; } = \"\"; [CalculatedLower(nameof(Text)), Column(\"LOW\")] public string Low2 { get; set; } = \"\";")]
    [InlineData("public string Text { get; set; } = \"\"; [CalculatedLower(nameof(Text)), Column(\" \")] public string Low { get; set; } = \"\";")]
    public void Ordinary_calculated_alias_clashes_stay_ORMLITE023(string members)
    {
        var run = MappingGenerator.Run("[Table(\"t\")] public class T { public Guid Id { get; set; } " + members + " }");

        var error = Assert.Single(run.Diagnostics);
        Assert.Equal("ORMLITE023", error.Id);
        Assert.Contains("a calculated field needs a distinct nonempty read alias", error.GetMessage());
    }

    private const string Reusing = """
        [Variant("a")] public sealed class A : R
        {
            private int cache;
            public int Seen { get; set; }
            public int Mine() => cache;
        }
        """;

    [Fact(DisplayName = "a variant member named like a private root member, which it cannot see, hides nothing and builds")]
    public void Variants_may_reuse_private_root_names()
    {
        var run = MappingGenerator.Run("""
            [SingleTable("f", "kind")] public abstract class R { public Guid Id { get; set; } private int cache; public int Peek() => cache; }
            """ + Reusing);

        Assert.Empty(run.Diagnostics);
        Assert.Equal(["id", "seen", "kind"], new GeneratedApi(run.Load(), "A").Descriptor.ColumnNames);
    }

    [Fact(DisplayName = "a variant member named like an internal member of a root base in another assembly hides nothing and builds")]
    public void Variants_may_reuse_internal_names_of_other_assemblies()
    {
        var run = MappingGenerator.Run("""
            [SingleTable("f", "kind")] public abstract class R : Library.Stamped { public Guid Id { get; set; } }
            """ + Reusing, "public abstract class Stamped { internal int cache; }");

        Assert.Empty(run.Diagnostics);
        Assert.DoesNotContain(run.Output.GetDiagnostics(), d => d.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error);
    }

    [Fact(DisplayName = "a variant field named like a protected root field, even without `new`, is ORMLITE055")]
    public void Variants_cannot_reuse_names_they_see()
    {
        var run = MappingGenerator.Run("""
            [SingleTable("f", "kind")] public abstract class R { public Guid Id { get; set; } protected int seen; }
            [Variant("a")] public sealed class A : R { private int seen; public int Mine() => seen; }
            """);

        var error = Assert.Single(run.Diagnostics, d => d.Id == "ORMLITE055");
        Assert.Equal("'A' is part of a single-table family and " + string.Format(Message, "seen"), error.GetMessage());
    }

    public abstract class Shape
    {
        public Guid Id { get; set; }
    }

    public sealed class Circle : Shape
    {
        public int Radius { get; set; }
    }

    public sealed class Dot
    {
        public Guid Id { get; set; }

        public int Size { get; set; }
    }

    static VariantMemberRuleTests()
    {
        OrmMeta.Register<Shape>(EntityDescriptor.Of("Shape", "rule_shapes", true)
            .Property("Id", "id", ColumnType.Uuid, false, true)
            .Property("Radius", "radius", ColumnType.Int32, true, false)
            .Discriminator("kind", null));
        OrmMeta.Register<Circle>(EntityDescriptor.Of("Circle", "rule_shapes", false)
            .Property("Id", "id", ColumnType.Uuid, false, true)
            .Property("Radius", "radius", ColumnType.Int32, true, false)
            .Discriminator("kind", "circle"));
        OrmMeta.Register<Dot>(EntityDescriptor.Of("Dot", "rule_dots", true)
            .Property("Id", "id", ColumnType.Uuid, false, true)
            .Property("Size", "size", ColumnType.Int32, false, false));
    }

    // PostgreSQL's rendering with a bind-parameter limit of its own, so a chunk holds as few rows as a test needs.
    private sealed class CappedProvider(int max) : ISqlProvider
    {
        public string Id => "postgres";

        public CapabilitySet Capabilities => PostgresProvider.Instance.Capabilities;

        public ISerializer CreateSerializer() => PostgresProvider.Instance.CreateSerializer();

        public Node Lower(Node tree) => PostgresProvider.Instance.Lower(tree);

        public int MaxBindParameters => max;
    }

    private static OrmContext Capped(int max) => new(new ClosedDataSource(), new CappedProvider(max));

    [Fact(DisplayName = "a variant's bulk insert counts its discriminator among the bound columns that size a chunk")]
    public async Task Bulk_insert_chunks_count_the_discriminator()
    {
        var circle = new Row<Circle>().With(c => c.Id, Guid.Empty).With(c => c.Radius, 1);
        var dot = new Row<Dot>().With(d => d.Id, Guid.Empty).With(d => d.Size, 1);

        var wide = await Assert.ThrowsAsync<InvalidOperationException>(
            () => new Query<Circle>(Capped(2), _ => new Circle()).InsertManyAsync([circle]));
        var fits = await Assert.ThrowsAsync<InvalidOperationException>(
            () => new Query<Circle>(Capped(3), _ => new Circle()).InsertManyAsync([circle, circle]));
        var plain = await Assert.ThrowsAsync<InvalidOperationException>(
            () => new Query<Dot>(Capped(2), _ => new Dot()).InsertManyAsync([dot]));

        Assert.Equal("a row of 3 bound columns exceeds the dialect's capacity of 2 bind parameters per statement.", wide.Message);
        Assert.Equal("the Unit tier opens no connection", fits.Message);
        Assert.Equal("the Unit tier opens no connection", plain.Message);
    }

    [Fact(DisplayName = "an empty bulk insert is refused before any statement, and a root's bulk insert names no variant")]
    public async Task Empty_and_root_bulk_inserts_are_refused()
    {
        var empty = await Assert.ThrowsAsync<InvalidOperationException>(
            () => new Query<Circle>(Capped(2), _ => new Circle()).InsertManyAsync([]));
        var root = await Assert.ThrowsAsync<InvalidOperationException>(
            () => new Query<Shape>(Capped(9), _ => new Circle()).InsertManyAsync([new Row<Shape>().With(s => s.Id, Guid.Empty)]));

        Assert.Equal("InsertManyAsync needs at least one row.", empty.Message);
        Assert.StartsWith("rule_shapes is the table of a single-table family, and a bulk insert through its root names no variant",
            root.Message);
    }

    [Fact(DisplayName = "an override whose own attributes repeat its root's mapping exactly builds: the key by [Key] and a required override included")]
    public void Overrides_that_repeat_the_root_mapping_build()
    {
        var run = MappingGenerator.Run("""
            [SingleTable("f", "kind")] public abstract class R
            {
                public virtual Guid Id { get; set; }
                [Numeric(10, 2)] public virtual decimal Price { get; set; }
                [Column("stored_text")] public virtual string Text { get; set; } = "";
            }
            [Variant("a")] public sealed class A : R
            {
                [Key] public override Guid Id { get; set; }
                [Numeric(10, 2)] public override decimal Price { get; set; }
                [Column("stored_text")] public required override string Text { get; set; }
            }
            """);
        var assembly = run.Load();

        Assert.Empty(run.Diagnostics);
        Assert.Equal(["id", "price", "stored_text", "kind"], new GeneratedApi(assembly, "A").Descriptor.ColumnNames);
    }

    [Theory(DisplayName = "an override whose own attributes map a root column otherwise than the root in any part is ORMLITE055")]
    [InlineData("[Numeric(10, 2)] public virtual decimal Price { get; set; }", "[Numeric(12, 2)] public override decimal Price { get; set; }", "Price")]
    [InlineData("public virtual string Code { get; set; } = \"\";", "[Key] public override string Code { get; set; } = \"\";", "Code")]
    public void Overrides_that_map_a_root_column_otherwise_are_errors(string root, string variant, string member)
    {
        var run = MappingGenerator.Run("[SingleTable(\"f\", \"kind\")] public abstract class R { public Guid Id { get; set; } "
            + root + " } [Variant(\"a\")] public sealed class A : R { " + variant + " }");

        var error = Assert.Single(run.Diagnostics, d => d.Id == "ORMLITE055");
        Assert.StartsWith("'A' is part of a single-table family and maps '" + member + "' otherwise than its root 'R'.",
            error.GetMessage());
    }

    // An embedded leaf addr_city beside a property mapped to addr_city, on a class that `attribute` makes an entity.
    private static string EmbeddedClash(string attribute, string declaration, string rest) =>
        "public class Address { public string? City { get; set; } } [" + attribute + "] public " + declaration
        + " { public Guid Id { get; set; } [Column(\"addr_city\")] public string City { get; set; } = \"\"; "
        + "[Embedded(\"addr\")] public Address? Address { get; set; } } " + rest;

    [Fact(DisplayName = "an embedded leaf that repeats a column of a family is one ORMLITE052 for the family, with no ORMLITE051")]
    public void Embedded_clashes_are_judged_once_by_the_family()
    {
        var run = MappingGenerator.Run(EmbeddedClash("SingleTable(\"f\", \"kind\")", "abstract class R",
            "[Variant(\"a\")] public sealed class A : R { }"));

        Assert.Equal(["ORMLITE052"], run.Ids);
        Assert.Contains("maps column 'addr_city' more than once", run.Single("ORMLITE052").GetMessage());
    }

    [Fact(DisplayName = "an embedded leaf that repeats a column of an ordinary entity stays one ORMLITE051")]
    public void Ordinary_embedded_clashes_stay_ORMLITE051()
    {
        var run = MappingGenerator.Run(EmbeddedClash("Table(\"t\")", "class T", ""));

        Assert.Equal(["ORMLITE051"], run.Ids);
    }
}
