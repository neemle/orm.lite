namespace Neemle.OrmLite.Tests.Integration.ConsumerBuild;

// Each refusal of a single-table family (SingleTableReader) as a package consumer meets it: the packed generator runs
// inside the compiler of a real `dotnet build`, which fails with the ORMLITE error at the fixture's own token and writes no
// assembly (TL ruling f6938f06, section 2b). The Unit tier asserts the same refusals as Diagnostic objects of an in-memory
// driver; the fixtures here are this tier's own.
public sealed class SingleTableRefusalBuildTests
{
    private const string Closed = "ORMLITE052";

    private const string Unsupported = "ORMLITE055";

    private const string Unnameable = "ORMLITE025";

    internal static readonly Dictionary<string, ConsumerBuild.Refusal> Rows = new()
    {
        ["an override mapped otherwise than its root"] = new(Unsupported, ["maps 'Text' otherwise than its root 'Root'"], """
            [SingleTable("remap_family", "kind")]
            public abstract class Root
            {
                public Guid Id { get; set; }

                public virtual string Text { get; set; } = "";
            }

            [Variant("a")]
            public sealed class /*@*/Remapping : Root
            {
                [Column("other_text")] public override string Text { get; set; } = "";
            }
            """),
        ["an override left out where its root maps a column"] = new(Unsupported, ["maps 'Text' otherwise than its root 'Note'"], """
            [SingleTable("left_out_family", "kind")]
            public abstract class Note
            {
                public Guid Id { get; set; }

                [Column("body")] public abstract string Text { get; set; }
            }

            [Variant("plain")]
            public sealed class /*@*/PlainNote : Note
            {
                [NotAColumn] public override string Text { get; set; } = "";
            }
            """),
        ["a root without a table"] = new(Closed, ["[SingleTable] on 'Shape' needs a table and a discriminator column name"], """
            [SingleTable(null!, "kind")]
            public abstract class /*@*/Shape
            {
                public Guid Id { get; set; }
            }

            [Variant("circle")] public sealed class Circle : Shape { }
            """),
        ["a root without a discriminator column"] = new(Closed, ["[SingleTable] on 'Shape' needs a table and a discriminator column name"], """
            [SingleTable("shapes", null!)]
            public abstract class /*@*/Shape
            {
                public Guid Id { get; set; }
            }

            [Variant("circle")] public sealed class Circle : Shape { }
            """),
        ["a variant without a discriminator value"] = new(Closed, ["[Variant] on 'Circle' needs a non-empty discriminator value"], """
            [SingleTable("shapes", "kind")]
            public abstract class Shape
            {
                public Guid Id { get; set; }
            }

            [Variant(null!)] public sealed class /*@*/Circle : Shape { }
            """),
        ["a concrete root"] = new(Closed, ["[SingleTable] root 'Shape' must be abstract"], """
            [SingleTable("shapes", "kind")]
            public class /*@*/Shape
            {
                public Guid Id { get; set; }
            }

            [Variant("circle")] public sealed class Circle : Shape { }
            """),
        ["an unsealed variant"] = new(Closed, ["[Variant] class 'Circle' must be sealed"], """
            [SingleTable("shapes", "kind")]
            public abstract class Shape
            {
                public Guid Id { get; set; }
            }

            [Variant("circle")] public class /*@*/Circle : Shape { }
            """),
        ["one discriminator value on two variants"] = new(Closed, ["declares the discriminator value 'round' on more than one [Variant] (Circle, Disc)"], """
            [SingleTable("shapes", "kind")]
            public abstract class /*@*/Shape
            {
                public Guid Id { get; set; }
            }

            [Variant("round")] public sealed class Circle : Shape { }

            [Variant("round")] public sealed class Disc : Shape { }
            """),
        ["a variant that is also a table"] = new(Closed, ["'Circle' is a [SingleTable] root or [Variant] and also a [Table] or [View]"], """
            [SingleTable("shapes", "kind")]
            public abstract class Shape
            {
                public Guid Id { get; set; }
            }

            [Variant("circle")] [Table("circles")] public sealed class /*@*/Circle : Shape { }
            """),
        ["a root that is also a view"] = new(Closed,
            ["'Shape' is a [SingleTable] root or [Variant] and also a [Table] or [View]", "[Variant] class 'Circle' must derive directly from a [SingleTable] root"], """
            [SingleTable("shapes", "kind")] [View("shape_view")]
            public class /*@*/Shape
            {
                public Guid Id { get; set; }
            }

            [Variant("circle")] public sealed class /*@*/Circle : Shape { }
            """),
        ["a variant of a class that is no root"] = new(Closed, ["[Variant] class 'Square' must derive directly from a [SingleTable] root"], """
            [SingleTable("shapes", "kind")]
            public abstract class Shape
            {
                public Guid Id { get; set; }
            }

            [Variant("circle")] public sealed class Circle : Shape { }

            public abstract class Polygon
            {
                public Guid Id { get; set; }
            }

            [Variant("square")] public sealed class /*@*/Square : Polygon { }
            """),
        ["a root with soft delete"] = new(Unsupported, ["'Shape' is part of a single-table family and declares [SoftDelete]"], """
            [SoftDelete(Tenant = SoftDeleteAttribute.Platform, History = RowHistoryMode.Off)] [SingleTable("shapes", "kind")]
            public abstract class /*@*/Shape
            {
                public Guid Id { get; set; }

                public DateTime? DeletedAt { get; set; }
            }

            [Variant("circle")] public sealed class Circle : Shape { }
            """),
        ["a root with a foreign key"] = new(Unsupported, ["'Shape' is part of a single-table family and declares [SoftDelete], a [ForeignKey]"], """
            [Table("canvases")]
            public class Canvas
            {
                public Guid Id { get; set; }
            }

            [SingleTable("shapes", "kind")]
            public abstract class /*@*/Shape
            {
                public Guid Id { get; set; }

                public Guid? CanvasId { get; set; }

                [Reference(nameof(CanvasId))] [ForeignKey("fk_shapes_canvas", Neemle.OrmLite.Nodes.ReferentialAction.SetNull)]
                public Canvas? Canvas { get; set; }
            }
            """),
        ["a root with a one-to-one"] = new(Unsupported, ["'Shape' is part of a single-table family and declares [SoftDelete], a [ForeignKey] or a one-to-one"], """
            [Table("details")]
            public class Detail
            {
                [Key] public Guid Id { get; set; }

                public Guid? ShapeId { get; set; }

                [OneToOne(nameof(ShapeId), nameof(Shape.Detail))]
                [ForeignKey("fk_details_shape", Neemle.OrmLite.Nodes.ReferentialAction.Restrict), OneToOneUnique("uq_details_shape")]
                public Shape? Shape { get; set; }
            }

            [SingleTable("shapes", "kind")]
            public abstract class /*@*/Shape
            {
                public Guid Id { get; set; }

                [InverseOneToOne(nameof(Detail.Shape))] public Detail? Detail { get; set; }
            }
            """),
        ["a variant that declares its root's members again"] = new(Unsupported,
            ["declares 'Code' again, which its root 'Shape' already maps", "declares 'Canvas' again, which its root 'Shape' already maps", "declares 'Name' again, which its root 'Shape' already maps"], """
            [Table("canvases")]
            public class Canvas
            {
                public Guid Id { get; set; }
            }

            [SingleTable("shapes", "kind")]
            public abstract class Shape
            {
                public Guid Id { get; set; }

                public string Code { get; set; } = "";

                public string Name { get; set; } = "";

                public Guid CanvasId { get; set; }

                [Reference(nameof(CanvasId))] public virtual Canvas? Canvas { get; set; }
            }

            [Variant("circle")]
            public sealed class /*@*/Circle : Shape
            {
                public new string Code { get; set; } = "";

                public new string Name { get; set; } = "";

                public override Canvas? Canvas { get; set; }
            }
            """),
        ["a variant's own calculated field"] = new(Unsupported, ["declares the calculated field 'TagLow' of its own"], """
            [SingleTable("shapes", "kind")]
            public abstract class Shape
            {
                public Guid Id { get; set; }

                public string Text { get; set; } = "";

                [CalculatedLower(nameof(Text))] public virtual string Low { get; set; } = "";
            }

            [Variant("circle")]
            public sealed class /*@*/Circle : Shape
            {
                [System.ComponentModel.Description("inherits the root's calculated field")]
                public override string Low { get; set; } = "";

                public string Tag { get; set; } = "";

                [CalculatedLower(nameof(Tag))] public string TagLow { get; set; } = "";
            }
            """),
        ["a variant's own many-to-many"] = new(Unsupported, ["'Circle' is part of a single-table family and declares a [ManyToMany] of its own"], """
            using System.Collections.Generic;

            [Table("tags")]
            public class Tag
            {
                public Guid Id { get; set; }
            }

            [SingleTable("shapes", "kind")]
            public abstract class Shape
            {
                public Guid Id { get; set; }

                [ManyToMany("shape_tags", "shape_id", "tag_id")] public List<Tag> Tags { get; set; } = [];
            }

            [Variant("circle")]
            public sealed class /*@*/Circle : Shape
            {
                [ManyToMany("circle_tags", "circle_id", "tag_id")] public List<Tag> Marks { get; set; } = [];
            }
            """),
        ["a variant's own key"] = new(Unsupported, ["'Circle' is part of a single-table family and has a key of its own, 'Serial'"], """
            [SingleTable("shapes", "kind")]
            public abstract class Shape
            {
                public string Name { get; set; } = "";
            }

            [Variant("circle")]
            public sealed class /*@*/Circle : Shape
            {
                [Key] public Guid Serial { get; set; }
            }
            """),
        ["a generic variant"] = new(Unnameable, ["Entity 'Circle' cannot be named by the generated code"], """
            [SingleTable("shapes", "kind")]
            public abstract class Shape
            {
                public Guid Id { get; set; }
            }

            [Variant("circle")]
            public sealed class /*@*/Circle<T> : Shape
            {
                public int Radius { get; set; }
            }
            """),
        ["a variant with a key of its own beside its root's"] = new(Unsupported,
            ["'Circle' is part of a single-table family and has a key of its own, 'Serial'"], """
            [SingleTable("shapes", "kind")]
            public abstract class Shape
            {
                public Guid Id { get; set; }
            }

            [Variant("circle")]
            public sealed class /*@*/Circle : Shape
            {
                [Key] public long Serial { get; set; }
            }
            """),
        ["a variant's own generated key"] = new(Unsupported, ["'Circle' is part of a single-table family and has a key of its own, 'Serial', marked [DatabaseGenerated]"], """
            [SingleTable("shapes", "kind")]
            public abstract class Shape
            {
                public string Name { get; set; } = "";
            }

            [Variant("circle")]
            public sealed class /*@*/Circle : Shape
            {
                [Key, DatabaseGenerated] public long Serial { get; set; }
            }
            """),
        ["a variant's own version"] = new(Unsupported, ["'Circle' is part of a single-table family and declares the [Version] 'Rev' of its own"], """
            [SingleTable("shapes", "kind")]
            public abstract class Shape
            {
                public Guid Id { get; set; }
            }

            [Variant("circle")]
            public sealed class /*@*/Circle : Shape
            {
                [Version] public long Rev { get; set; }
            }
            """),
        ["a variant's own version beside the root's"] = new(Unsupported,
            ["the root 'Ledger' already has its [Version] 'Rev' (a second one is ORMLITE042), "
                + "so remove [Version] from the variant"], """
            [SingleTable("versioned_family", "kind")]
            public abstract class Ledger
            {
                public Guid Id { get; set; }

                [Version] public long Rev { get; set; }
            }

            [Variant("entry")]
            public sealed class /*@*/Entry : Ledger
            {
                [Version] public long Own { get; set; }
            }
            """, Named: ["ORMLITE042"]),
        ["a variant's own class index"] = new(Unsupported, ["'Circle' is part of a single-table family and declares an [Index] of its own"], """
            [SingleTable("shapes", "kind")]
            public abstract class Shape
            {
                public Guid Id { get; set; }
            }

            [Variant("circle")] [Index("Radius")]
            public sealed class /*@*/Circle : Shape
            {
                public int Radius { get; set; }
            }
            """),
        ["a variant's own property index"] = new(Unsupported, ["'Circle' is part of a single-table family and declares an [Index] of its own"], """
            [SingleTable("shapes", "kind")]
            public abstract class Shape
            {
                public Guid Id { get; set; }
            }

            [Variant("circle")]
            public sealed class /*@*/Circle : Shape
            {
                [Index] public int Radius { get; set; }
            }
            """),
        ["one variant property name on two columns"] = new(Closed, ["has more than one variant property 'Size' on different columns (circle_size, square_size)"], """
            [SingleTable("shapes", "kind")]
            public abstract class /*@*/Shape
            {
                public Guid Id { get; set; }
            }

            [Variant("circle")]
            public sealed class Circle : Shape
            {
                [Column("circle_size")] public int Size { get; set; }
            }

            [Variant("square")]
            public sealed class Square : Shape
            {
                [Column("square_size")] public int Size { get; set; }
            }
            """),
        ["a discriminator named like a column"] = new(Closed, ["'Shape' maps column 'id' more than once"], """
            [SingleTable("shapes", "id")]
            public abstract class /*@*/Shape
            {
                public Guid Id { get; set; }
            }

            [Variant("circle")] public sealed class Circle : Shape { }
            """),
    };

    [SkippableFact]
    public void A_variant_relationship_foreign_key_has_only_the_family_diagnostic()
    {
        Skip.IfNot(ConsumerBuild.Available, ConsumerBuild.PackagesVariable + " is not set");
        var result = ConsumerBuild.Build("""
            [Table("canvases")]
            public class Canvas { public Guid Id { get; set; } }

            [SingleTable("shapes", "kind")]
            public abstract class Shape { public Guid Id { get; set; } }

            [Variant("circle")]
            public sealed class /*@*/Circle : Shape
            {
                public Guid? CanvasId { get; set; }

                [Reference(nameof(CanvasId))]
                [ForeignKey("fk_circles_canvas", Neemle.OrmLite.Nodes.ReferentialAction.SetNull)]
                public Canvas? Canvas { get; set; }
            }
            """);
        result.AssertRefused(Unsupported, "'Circle' is part of a single-table family");
    }

    [SkippableFact]
    public void A_variant_relationship_one_to_one_has_only_the_family_diagnostic()
    {
        Skip.IfNot(ConsumerBuild.Available, ConsumerBuild.PackagesVariable + " is not set");
        var result = ConsumerBuild.Build("""
            [Table("details")]
            public class Detail
            {
                [Key] public Guid Id { get; set; }

                public Guid? CircleId { get; set; }

                [OneToOne(nameof(CircleId), nameof(global::Consumer.Circle.Detail))]
                [ForeignKey("fk_details_circle", Neemle.OrmLite.Nodes.ReferentialAction.Restrict)]
                [OneToOneUnique("uq_details_circle")]
                public Circle? Circle { get; set; }
            }

            [SingleTable("shapes", "kind")]
            public abstract class Shape { public Guid Id { get; set; } }

            [Variant("circle")]
            public sealed class /*@*/Circle : Shape
            {
                [InverseOneToOne(nameof(global::Consumer.Detail.Circle))]
                public Detail? Detail { get; set; }
            }
            """);
        result.AssertRefused(Unsupported, "'Circle' is part of a single-table family");
    }

    [SkippableFact]
    public void A_variant_owned_pair_leaves_the_ordinary_pairs_and_join_constraints_intact()
    {
        Skip.IfNot(ConsumerBuild.Available, ConsumerBuild.PackagesVariable + " is not set");
        var result = ConsumerBuild.Build("""
            using Neemle.OrmLite.Nodes;

            [Table("publishers")]
            public class Publisher
            {
                [Key] public Guid Id { get; set; }

                [InverseOneToOne(nameof(AuditCard.Publisher))]
                public AuditCard? Card { get; set; }
            }

            [Table("labels")]
            public class Label { [Key] public Guid Id { get; set; } }

            [Table("audit_cards")]
            public class AuditCard
            {
                [Key] public Guid Id { get; set; }
                public Guid? PublisherId { get; set; }

                [InverseOneToOne(nameof(AnnotatedInvoice.AuditCard))]
                public AnnotatedInvoice? Invoice { get; set; }

                [OneToOne(nameof(PublisherId), nameof(global::Consumer.Publisher.Card))]
                [ForeignKey("fk_audit_card_publisher", ReferentialAction.Restrict)]
                [OneToOneUnique("uq_audit_card_publisher")]
                public Publisher? Publisher { get; set; }

                [ManyToMany("audit_card_labels", "card_id", "label_id")]
                [LinkForeignKey(LinkForeignKeyEnd.Target, "fk_audit_card_labels_label", ReferentialAction.Cascade)]
                public List<Label> Labels { get; set; } = [];
            }

            [SingleTable("invoices", "kind")]
            public abstract class Invoice { [Key] public Guid Id { get; set; } }

            [Variant("annotated")]
            public sealed class /*@*/AnnotatedInvoice : Invoice
            {
                public Guid? AuditCardId { get; set; }

                [OneToOne(nameof(AuditCardId), nameof(global::Consumer.AuditCard.Invoice))]
                [ForeignKey("fk_annotated_invoice_card", ReferentialAction.Restrict)]
                [OneToOneUnique("uq_annotated_invoice_card")]
                public AuditCard? AuditCard { get; set; }
            }
            """);
        result.AssertRefused(Unsupported, "'AnnotatedInvoice' is part of a single-table family");

        var generated = result.ReadGeneratedSources();
        Assert.Contains("\"fk_audit_card_publisher\"", generated, StringComparison.Ordinal);
        Assert.Contains("\"uq_audit_card_publisher\"", generated, StringComparison.Ordinal);
        Assert.Contains("\"fk_audit_card_labels_label\"", generated, StringComparison.Ordinal);
        Assert.DoesNotContain("\"fk_annotated_invoice_card\"", generated, StringComparison.Ordinal);
        Assert.DoesNotContain("\"uq_annotated_invoice_card\"", generated, StringComparison.Ordinal);
    }

    [SkippableFact]
    public void Inherited_root_constraints_report_the_declaring_roots()
    {
        Skip.IfNot(ConsumerBuild.Available, ConsumerBuild.PackagesVariable + " is not set");
        var result = ConsumerBuild.Build("""
            using Neemle.OrmLite.Nodes;

            [Table("hubs")]
            public class Hub { [Key] public Guid Id { get; set; } }

            [SingleTable("deliveries", "kind")]
            public abstract class /*@*/Delivery
            {
                [Key] public Guid Id { get; set; }
                public Guid? HubId { get; set; }

                [Reference(nameof(HubId))]
                [ForeignKey("fk_deliveries_hub", ReferentialAction.Restrict)]
                public Hub? Hub { get; set; }
            }

            [Variant("express")]
            public sealed class ExpressDelivery : Delivery { }

            [Table("ledger_entries")]
            public class LedgerEntry
            {
                [Key] public Guid Id { get; set; }
                public Guid? StatementId { get; set; }

                [OneToOne(nameof(StatementId), nameof(global::Consumer.Statement.Entry))]
                [ForeignKey("fk_ledger_entries_statement", ReferentialAction.Restrict)]
                [OneToOneUnique("uq_ledger_entries_statement")]
                public Statement? Statement { get; set; }
            }

            [SingleTable("statements", "kind")]
            public abstract class /*@*/Statement
            {
                [Key] public Guid Id { get; set; }

                [InverseOneToOne(nameof(LedgerEntry.Statement))]
                public LedgerEntry? Entry { get; set; }
            }

            [Variant("annual")]
            public sealed class AnnualStatement : Statement { }
            """);
        const string reason = " is part of a single-table family and declares [SoftDelete], a [ForeignKey] or a one-to-one";
        result.AssertRefused(Unsupported, "'Delivery'" + reason, "'Statement'" + reason);
        var errors = result.Errors.OrderBy(e => e.Line).ToArray();
        Assert.StartsWith("'Delivery'", errors[0].Message, StringComparison.Ordinal);
        Assert.StartsWith("'Statement'", errors[1].Message, StringComparison.Ordinal);
    }

    [SkippableFact]
    public void Inherited_root_constraints_and_a_redeclared_container_report_the_declaring_classes()
    {
        Skip.IfNot(ConsumerBuild.Available, ConsumerBuild.PackagesVariable + " is not set");
        var result = ConsumerBuild.Build("""
            using Neemle.OrmLite.Nodes;

            [Table("hubs")]
            public class Hub { [Key] public Guid Id { get; set; } }

            public class Address { public string City { get; set; } = ""; }

            [SingleTable("deliveries", "kind")]
            public abstract class /*@*/Delivery
            {
                [Key] public Guid Id { get; set; }
                public Guid? HubId { get; set; }

                [Reference(nameof(HubId))]
                [ForeignKey("fk_deliveries_hub", ReferentialAction.Restrict)]
                public Hub? Hub { get; set; }

                [Embedded("origin")]
                public virtual Address Origin { get; set; } = new();
            }

            [Variant("express")]
            public sealed class /*@*/ExpressDelivery : Delivery
            {
                public override Address Origin { get; set; } = new();
            }

            [Table("ledger_entries")]
            public class LedgerEntry
            {
                [Key] public Guid Id { get; set; }
                public Guid? StatementId { get; set; }

                [OneToOne(nameof(StatementId), nameof(global::Consumer.Statement.Entry))]
                [ForeignKey("fk_ledger_entries_statement", ReferentialAction.Restrict)]
                [OneToOneUnique("uq_ledger_entries_statement")]
                public Statement? Statement { get; set; }
            }

            [SingleTable("statements", "kind")]
            public abstract class /*@*/Statement
            {
                [Key] public Guid Id { get; set; }

                [InverseOneToOne(nameof(LedgerEntry.Statement))]
                public LedgerEntry? Entry { get; set; }
            }

            [Variant("annual")]
            public sealed class AnnualStatement : Statement { }
            """);
        result.AssertRefused(Unsupported,
            "'Delivery' is part of a single-table family and declares [SoftDelete], a [ForeignKey] or a one-to-one",
            "'ExpressDelivery' is part of a single-table family and declares 'Origin' again",
            "'Statement' is part of a single-table family and declares [SoftDelete], a [ForeignKey] or a one-to-one");
    }

    [SkippableFact]
    public void A_mismatched_variant_pair_retains_the_independent_inverse_diagnostic()
    {
        Skip.IfNot(ConsumerBuild.Available, ConsumerBuild.PackagesVariable + " is not set");
        var result = ConsumerBuild.Build("""
            using Neemle.OrmLite.Nodes;

            [Table("audit_cards")]
            public class AuditCard
            {
                [Key] public Guid Id { get; set; }

                [InverseOneToOne(nameof(AnnotatedInvoice.AuditCard))]
                public AnnotatedInvoice? /*@*/Invoice { get; set; }
            }

            [Table("dispatch_notes")]
            public class DispatchNote
            {
                [Key] public Guid Id { get; set; }

                [InverseOneToOne(nameof(AnnotatedInvoice.AuditCard))]
                public AnnotatedInvoice? Invoice { get; set; }
            }

            [SingleTable("invoices", "kind")]
            public abstract class Invoice { [Key] public Guid Id { get; set; } }

            [Variant("annotated")]
            public sealed class /*@*/AnnotatedInvoice : Invoice
            {
                public Guid? NoteId { get; set; }

                [OneToOne(nameof(NoteId), nameof(global::Consumer.DispatchNote.Invoice))]
                [ForeignKey("fk_annotated_invoice_note", ReferentialAction.Restrict)]
                [OneToOneUnique("uq_annotated_invoice_note")]
                public DispatchNote? AuditCard { get; set; }
            }
            """);
        Assert.True(result.ExitCode != 0, result.Output);
        Assert.False(result.AssemblyWritten, result.Output);
        Assert.True(result.Errors.Count == 2, result.Output);
        Assert.Equal(new[] { "ORMLITE036", Unsupported }, result.OrmLiteIds.Order(StringComparer.Ordinal));
        var errors = result.Errors.OrderBy(e => e.Line).ToArray();
        Assert.Equal(("Fixture.cs", "ORMLITE036", result.Marks[0]), (errors[0].File, errors[0].Id,
            (errors[0].Line, errors[0].Column)));
        Assert.Contains("'AuditCard.Invoice': InvalidInverse", errors[0].Message, StringComparison.Ordinal);
        Assert.Equal(("Fixture.cs", Unsupported, result.Marks[1]), (errors[1].File, errors[1].Id,
            (errors[1].Line, errors[1].Column)));
        Assert.Contains("'AnnotatedInvoice' is part of a single-table family", errors[1].Message,
            StringComparison.Ordinal);
    }

    private const string HiddenEmbeddedContainer = """

        public sealed class Address
        {
            public string City { get; set; } = "";
        }

        [SingleTable("deliveries", "kind")]
        public abstract class Delivery
        {
            [Key] public Guid Id { get; set; }

            [Embedded("origin")]
            public Address Origin { get; set; } = new();
        }

        [Variant("express")]
        public sealed class /*@*/ExpressDelivery : Delivery
        {
            public new Address Origin { get; set; } = new();
            public Address /*@*/Extra { get; set; } = new();
        }
        """;

    [SkippableFact]
    public void A_hidden_embedded_container_reports_the_family_error_and_keeps_unrelated_errors()
    {
        Skip.IfNot(ConsumerBuild.Available, ConsumerBuild.PackagesVariable + " is not set");
        var result = ConsumerBuild.Build(HiddenEmbeddedContainer);
        Assert.True(result.ExitCode != 0, result.Output);
        Assert.False(result.AssemblyWritten, result.Output);
        Assert.True(result.Errors.Count == 2, result.Output);
        Assert.DoesNotContain("error CS", result.Output, StringComparison.Ordinal);
        Assert.Equal(new[] { "ORMLITE001", Unsupported }, result.OrmLiteIds.Order(StringComparer.Ordinal));
        var errors = result.Errors.OrderBy(e => e.Line).ToArray();
        Assert.Equal(("Fixture.cs", Unsupported, result.Marks[0]), (errors[0].File, errors[0].Id,
            (errors[0].Line, errors[0].Column)));
        Assert.Contains("'ExpressDelivery' is part of a single-table family and declares 'Origin' again",
            errors[0].Message, StringComparison.Ordinal);
        Assert.Equal(("Fixture.cs", "ORMLITE001", result.Marks[1]), (errors[1].File, errors[1].Id,
            (errors[1].Line, errors[1].Column)));
        Assert.Contains("no column mapping for property 'ExpressDelivery.Extra'", errors[1].Message,
            StringComparison.Ordinal);

        var generated = result.ReadGeneratedSources();
        Assert.Contains("class ExpressDeliveryOrm", generated, StringComparison.Ordinal);
        Assert.Contains(".Property(\"Origin.City\", \"origin_city\"", generated, StringComparison.Ordinal);
        Assert.Contains("class ConsumerSchema", generated, StringComparison.Ordinal);
        Assert.Contains("class ConsumerMigrations", generated, StringComparison.Ordinal);
        Assert.Contains("class OrmMigrationsInit", generated, StringComparison.Ordinal);
    }

    public static TheoryData<string> Cases => [.. Rows.Keys];

    [SkippableTheory]
    [MemberData(nameof(Cases))]
    public void A_family_the_generator_refuses_fails_the_consumer_build(string shape)
    {
        Skip.IfNot(ConsumerBuild.Available, ConsumerBuild.PackagesVariable + " is not set");
        Rows[shape].AssertRefused();
    }
}
