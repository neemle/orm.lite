using System.Data;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Tests.Unit.Mapping;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.SingleTable;

public sealed class SingleTableGeneratorTests
{
    private const string Model = """
        [SingleTable("messages", "kind")]
        public abstract class Message
        {
            [Key] public Guid Id { get; set; }
            public string Body { get; set; } = "";
        }

        [Variant("email")]
        public sealed class EmailMessage : Message
        {
            public string Address { get; set; } = "";
        }

        [Variant("sms")]
        public sealed class SmsMessage : Message
        {
            public int Segments { get; set; }
        }

        [Table("plain")]
        public class Plain { public Guid Id { get; set; } }
        """;

    private static readonly MappingGenerator Run = MappingGenerator.Run(Model);

    [Fact(DisplayName = "the root maps one managed table over the shared, every variant's (nullable) and the discriminator columns")]
    public void The_root_maps_the_union()
    {
        var root = new GeneratedApi(Run.Load(), "Message").Descriptor;

        Assert.Equal(
            [
                ("id", ColumnType.Uuid, false, true), ("body", ColumnType.Text, false, false),
                ("address", ColumnType.Text, true, false), ("segments", ColumnType.Int32, true, false),
                ("kind", ColumnType.Text, false, false),
            ],
            root.Columns.Select(c => (c.Column, c.Type, c.Nullable, c.Key)).ToArray());
        Assert.Equal(("messages", true, "kind", (string?)null), (root.Table, root.Managed, root.DiscriminatorColumn, root.DiscriminatorValue));
    }

    [Fact(DisplayName = "each variant maps the same table, unmanaged, over its own columns and its discriminator value")]
    public void Each_variant_maps_its_columns()
    {
        var email = new GeneratedApi(Run.Load(), "EmailMessage").Descriptor;

        Assert.Equal(["id", "body", "address", "kind"], email.ColumnNames);
        Assert.Equal(("messages", false, "email"), (email.Table, email.Managed, email.DiscriminatorValue));
    }

    [Fact(DisplayName = "Values writes the discriminator of the instance's own variant, and null for another variant's columns")]
    public void Values_write_the_discriminator()
    {
        var assembly = Run.Load();
        var root = new GeneratedApi(assembly, "Message");
        var sms = Activator.CreateInstance(root.Model("SmsMessage"))!;
        sms.GetType().GetProperty("Segments")!.SetValue(sms, 3);

        Assert.Equal([null, 3, "sms"], root.Values(sms).Skip(2).ToArray());
        Assert.Equal("sms", new GeneratedApi(assembly, "SmsMessage").Values(sms).Last());
    }

    [Fact(DisplayName = "Values of a root instance that is no declared variant throws instead of writing a guessed kind")]
    public void Values_refuse_an_undeclared_subclass()
    {
        var run = MappingGenerator.Run(Model + "public sealed class Other : Message { }");
        var root = new GeneratedApi(run.Load(), "Message");
        var other = Activator.CreateInstance(root.Model("Other"))!;

        var error = Assert.Throws<System.Reflection.TargetInvocationException>(() => root.Values(other)).InnerException!;

        Assert.Equal("messages.kind: 'Fixture.Other' is no declared [Variant] of global::Fixture.Message, so the row cannot be "
            + "read or written as one of its variants.", error.Message);
    }

    [Fact(DisplayName = "the root Map builds the concrete variant the discriminator names, through a static switch")]
    public void The_root_map_dispatches()
    {
        var root = new GeneratedApi(Run.Load(), "Message");
        using var email = Row("email", "a@b", DBNull.Value);
        using var sms = Row("sms", DBNull.Value, 2);

        dynamic first = root.Map(email);
        dynamic second = root.Map(sms);

        Assert.Equal(("EmailMessage", "a@b"), ((string)first.GetType().Name, (string)first.Address));
        Assert.Equal(("SmsMessage", 2), ((string)second.GetType().Name, (int)second.Segments));
        Assert.Contains("switch", Run.Generated);
    }

    [Fact(DisplayName = "the root Map refuses a discriminator value no variant declares")]
    public void The_root_map_refuses_an_unknown_value()
    {
        var root = new GeneratedApi(Run.Load(), "Message");
        using var fax = Row("fax", DBNull.Value, DBNull.Value);

        var error = Assert.Throws<InvalidOperationException>(() => root.Map(fax));

        Assert.StartsWith("messages.kind: 'fax' is no declared [Variant] of global::Fixture.Message", error.Message);
    }

    [Theory(DisplayName = "a family that is not closed and unambiguous is generator error ORMLITE052")]
    [InlineData("[SingleTable(\"f\", \"kind\")] public class R { public Guid Id { get; set; } } [Variant(\"a\")] public sealed class A : R { }", "must be abstract")]
    [InlineData("[SingleTable(\"f\", \"kind\")] public abstract class R { public Guid Id { get; set; } } [Variant(\"a\")] public class A : R { }", "must be sealed")]
    [InlineData("[SingleTable(\"f\", \"kind\")] public abstract class R { public Guid Id { get; set; } } [Variant(\"a\")] public sealed class A : R { } [Variant(\"a\")] public sealed class B : R { }", "value 'a' on more than one [Variant] (A, B)")]
    [InlineData("[SingleTable(\"f\", \"kind\")] public abstract class R { public Guid Id { get; set; } } [Variant(\"a\")] public sealed class A : R { public int X { get; set; } } [Variant(\"b\")] public sealed class B : R { public int X { get; set; } }", "column 'x' more than once")]
    [InlineData("[SingleTable(\"f\", \"id\")] public abstract class R { public Guid Id { get; set; } } [Variant(\"a\")] public sealed class A : R { }", "column 'id' more than once")]
    [InlineData("public abstract class R { public Guid Id { get; set; } } [Variant(\"a\")] public sealed class A : R { }", "must derive directly from a [SingleTable] root")]
    [InlineData("[SingleTable(\"\", \"kind\")] public abstract class R { public Guid Id { get; set; } } [Variant(\"a\")] public sealed class A : R { }", "needs a table and a discriminator column name")]
    [InlineData("[SingleTable(null!, \"kind\")] public abstract class R { public Guid Id { get; set; } } [Variant(\"a\")] public sealed class A : R { }", "needs a table and a discriminator column name")]
    [InlineData("[SingleTable(\"f\", null!)] public abstract class R { public Guid Id { get; set; } } [Variant(\"a\")] public sealed class A : R { }", "needs a table and a discriminator column name")]
    [InlineData("[SingleTable(\"f\", \"kind\")] public abstract class R { public Guid Id { get; set; } } [Variant(null!)] public sealed class A : R { }", "needs a non-empty discriminator value")]
    [InlineData("[SingleTable(\"f\", \"kind\")] public abstract class R { public Guid Id { get; set; } } [Variant(\"a\")] public sealed class A : R { [Column(\"a_code\")] public string Code { get; set; } = \"\"; } [Variant(\"b\")] public sealed class B : R { [Column(\"b_code\")] public string Code { get; set; } = \"\"; }", "more than one variant property 'Code' on different columns (a_code, b_code)")]
    [InlineData("[SingleTable(\"f\", \"kind\")] public abstract class R { public Guid Id { get; set; } } [Variant(\"a\")] [Table(\"x\")] public sealed class A : R { }", "'A' is a [SingleTable] root or [Variant] and also a [Table] or [View]")]
    [InlineData("[SingleTable(\"f\", \"kind\")] [View(\"v\")] public abstract class R { public Guid Id { get; set; } } [Variant(\"a\")] public sealed class A : R { }", "'R' is a [SingleTable] root or [Variant] and also a [Table] or [View]")]
    public void Open_or_ambiguous_families_are_errors(string source, string reason)
    {
        var error = Assert.Single(MappingGenerator.Run(source).Diagnostics,
            d => d.Id == "ORMLITE052" && d.GetMessage().Contains(reason, StringComparison.Ordinal));

        Assert.Equal(Microsoft.CodeAnalysis.DiagnosticSeverity.Error, error.Severity);
        Assert.Contains(reason, error.GetMessage());
    }

    private const string Family = "[SingleTable(\"f\", \"kind\")] public abstract class R { public Guid Id { get; set; } public DateTime? DeletedAt { get; set; } } ";

    private const string Other = "[Table(\"o\")] public class O { public Guid Id { get; set; } public Guid RId { get; set; } } ";

    [Theory(DisplayName = "a family member with soft delete, a [ForeignKey], a one-to-one or a variant [Index] is generator error ORMLITE055")]
    [InlineData("[SoftDelete] " + Family + "[Variant(\"a\")] public sealed class A : R { }", "'R' is part of a single-table family and declares [SoftDelete]")]
    [InlineData(Family + "[Variant(\"a\")] [SoftDelete] public sealed class A : R { }", "'A' is part of a single-table family and declares [SoftDelete]")]
    [InlineData(Other + "[SingleTable(\"f\", \"kind\")] public abstract class R { public Guid Id { get; set; } public Guid? OId { get; set; } [Reference(nameof(OId))] [ForeignKey(\"fk\", Neemle.OrmLite.Nodes.ReferentialAction.SetNull)] public O? O { get; set; } } [Variant(\"a\")] public sealed class A : R { }", "'R' is part of a single-table family and declares [SoftDelete], a [ForeignKey] or a one-to-one")]
    [InlineData(Family + "[Variant(\"a\")] public sealed class A : R { [ForeignKey(\"fk\", Neemle.OrmLite.Nodes.ReferentialAction.Cascade)] public Guid OId { get; set; } }", "'A' is part of a single-table family and declares [SoftDelete], a [ForeignKey] or a one-to-one")]
    [InlineData(Other + "[SingleTable(\"f\", \"kind\")] public abstract class R { public Guid Id { get; set; } [InverseOneToOne(nameof(global::Fixture.O.RId))] public O? O { get; set; } } [Variant(\"a\")] public sealed class A : R { }", "'R' is part of a single-table family and declares [SoftDelete], a [ForeignKey] or a one-to-one")]
    [InlineData(Family + Other + "[Variant(\"a\")] public sealed class A : R { [InverseOneToOne(nameof(global::Fixture.O.RId))] public O? O { get; set; } }", "'A' is part of a single-table family and declares [SoftDelete], a [ForeignKey] or a one-to-one")]
    [InlineData(Family + "[Variant(\"a\")] [Index(\"Code\")] public sealed class A : R { public string Code { get; set; } = \"\"; }", "'A' is part of a single-table family and declares an [Index]")]
    [InlineData(Family + Other + "[Variant(\"a\")] public sealed class A : R { [ManyToMany(\"a_o\", \"a_id\", \"o_id\")] public List<O> Os { get; set; } = []; }", "'A' is part of a single-table family and declares a [ManyToMany] of its own")]
    [InlineData(Other + "[SingleTable(\"f\", \"kind\")] public abstract class R { public Guid Id { get; set; } [ManyToMany(\"f_o\", \"f_id\", \"o_id\")] public List<O> Tags { get; set; } = []; } [Variant(\"a\")] public sealed class A : R { [ManyToMany(\"a_o\", \"a_id\", \"o_id\")] public List<O> Others { get; set; } = []; }", "'A' is part of a single-table family and declares a [ManyToMany] of its own")]
    [InlineData(Other + "[SingleTable(\"f\", \"kind\")] public abstract class R { public Guid Id { get; set; } [ManyToMany(\"f_o\", \"f_id\", \"o_id\")] public List<O> Os { get; set; } = []; } [Variant(\"a\")] public sealed class A : R { [ManyToMany(\"a_o\", \"a_id\", \"o_id\")] public new List<O> Os { get; set; } = []; }", "'A' is part of a single-table family and declares 'Os' again, which its root 'R' already maps")]
    [InlineData(Other + "[SingleTable(\"f\", \"kind\")] public abstract class R { public Guid Id { get; set; } public List<O> Os { get; set; } = []; } [Variant(\"a\")] public sealed class A : R { [Reference(\"AId\")] public new List<O> Os { get; set; } = []; }", "'A' is part of a single-table family and declares 'Os' again, which its root 'R' already maps")]
    [InlineData(Other + "[SingleTable(\"f\", \"kind\")] public abstract class R { public Guid Id { get; set; } public virtual List<O> Os { get; set; } = []; } [Variant(\"a\")] public sealed class A : R { public override List<O> Os { get; set; } = []; }", "'A' is part of a single-table family and declares 'Os' again, which its root 'R' already maps")]
    [InlineData(Other + "[SingleTable(\"f\", \"kind\")] public abstract class R { public Guid Id { get; set; } [ManyToMany(\"f_o\", \"f_id\", \"o_id\")] public virtual List<O> Os { get; set; } = []; } [Variant(\"a\")] public sealed class A : R { public override List<O> Os { get; set; } = []; }", "'A' is part of a single-table family and declares 'Os' again, which its root 'R' already maps")]
    [InlineData(Other + "[SingleTable(\"f\", \"kind\")] public abstract class R { public Guid Id { get; set; } public Guid OId { get; set; } [Reference(nameof(OId))] public O? O { get; set; } } [Variant(\"a\")] public sealed class A : R { [Reference(nameof(OId))] public new O? O { get; set; } }", "'A' is part of a single-table family and declares 'O' again, which its root 'R' already maps")]
    [InlineData(Other + "[SingleTable(\"f\", \"kind\")] public abstract class R { public Guid Id { get; set; } public Guid OId { get; set; } [Reference(nameof(OId))] public virtual O? O { get; set; } } [Variant(\"a\")] public sealed class A : R { public override O? O { get; set; } }", "'A' is part of a single-table family and declares 'O' again, which its root 'R' already maps")]
    [InlineData("[SingleTable(\"f\", \"kind\")] public abstract class R { public Guid Id { get; set; } public string Code { get; set; } = \"\"; } [Variant(\"a\")] public sealed class A : R { [Column(\"a_code\")] public new string Code { get; set; } = \"\"; }", "'A' is part of a single-table family and declares 'Code' again, which its root 'R' already maps")]
    [InlineData("public class V { public string City { get; set; } = \"\"; } [SingleTable(\"f\", \"kind\")] public abstract class R { public Guid Id { get; set; } [Embedded(\"home\")] public V Home { get; set; } = new(); } [Variant(\"a\")] public sealed class A : R { [Embedded(\"h2\")] public new V Home { get; set; } = new(); }", "'A' is part of a single-table family and declares 'Home' again, which its root 'R' already maps")]
    [InlineData("public class V { public string City { get; set; } = \"\"; } [SingleTable(\"f\", \"kind\")] public abstract class R { public Guid Id { get; set; } [Embedded(\"home\")] public virtual V Home { get; set; } = new(); } [Variant(\"a\")] public sealed class A : R { [Embedded(\"home\")] public override V Home { get; set; } = new(); }", "'A' is part of a single-table family and declares 'Home' again, which its root 'R' already maps")]
    [InlineData("[SingleTable(\"f\", \"kind\")] public abstract class R { public Guid Id { get; set; } } [Variant(\"a\")] public sealed class A : R { [Key] public Guid Other { get; set; } }", "'A' is part of a single-table family and has a key of its own, 'Other'")]
    [InlineData("[SingleTable(\"f\", \"kind\")] public abstract class R { public Guid Id { get; set; } } [Variant(\"a\")] public sealed class A : R { [Version] public long Rev { get; set; } }", "'A' is part of a single-table family and declares the [Version] 'Rev' of its own")]
    [InlineData("[SingleTable(\"f\", \"kind\")] public abstract class R { public string Name { get; set; } = \"\"; } [Variant(\"a\")] public sealed class A : R { [Key, DatabaseGenerated] public long Num { get; set; } }", "'A' is part of a single-table family and has a key of its own, 'Num', marked [DatabaseGenerated]")]
    [InlineData(Family + "[Variant(\"a\")] public sealed class A : R { [Index] public string Code { get; set; } = \"\"; }", "'A' is part of a single-table family and declares an [Index] of its own")]
    [InlineData("[SingleTable(\"f\", \"kind\")] public abstract class R { public Guid Id { get; set; } public abstract string Name { get; set; } } [Variant(\"a\")] public sealed class A : R { [Column(\"a_name\")] public override string Name { get; set; } = \"\"; }", "'A' is part of a single-table family and maps 'Name' otherwise than its root 'R'")]
    [InlineData("[SingleTable(\"f\", \"kind\")] public abstract class R { public Guid Id { get; set; } [Column(\"body\")] public abstract string Text { get; set; } } [Variant(\"a\")] public sealed class A : R { [NotAColumn] public override string Text { get; set; } = \"\"; }", "'A' is part of a single-table family and maps 'Text' otherwise than its root 'R'")]
    [InlineData("[SingleTable(\"f\", \"kind\")] public abstract class R { public Guid Id { get; set; } public abstract string Name { get; set; } } [Variant(\"a\")] public sealed class A : R { [Index] public override string Name { get; set; } = \"\"; }", "'A' is part of a single-table family and declares an [Index] of its own")]
    [InlineData("[SingleTable(\"f\", \"kind\")] public abstract class R { public Guid Id { get; set; } } [Variant(\"a\")] public sealed class A : R { public string Text { get; set; } = \"\"; [CalculatedLower(nameof(Text))] public string Low { get; set; } = \"\"; }", "'A' is part of a single-table family and declares the calculated field 'Low' of its own")]
    public void Unsupported_family_combinations_are_errors(string source, string reason)
    {
        var run = MappingGenerator.Run("using System.Collections.Generic; " + source);

        var error = Assert.Single(run.Diagnostics, d => d.Id == "ORMLITE055");
        Assert.Equal(Microsoft.CodeAnalysis.DiagnosticSeverity.Error, error.Severity);
        Assert.DoesNotContain(run.Diagnostics, d => d.Id == "ORMLITE026");
        Assert.DoesNotContain("on the root, which", error.GetMessage());
        Assert.Contains(reason, error.GetMessage());
    }

    [Fact(DisplayName = "a variant's override of a root property maps the root's column in the variant's own descriptor")]
    public void Overrides_keep_the_root_column()
    {
        var run = MappingGenerator.Run("""
            [SingleTable("f", "kind")] public abstract class R { public Guid Id { get; set; } [Column("title")] public abstract string Name { get; set; } }
            [Variant("a")] public sealed class A : R { public override string Name { get; set; } = ""; public int Extra { get; set; } }
            """);
        var assembly = run.Load();

        Assert.Equal(
            [("Id", "id"), ("Name", "title"), ("Extra", "extra"), ("<discriminator>", "kind")],
            new GeneratedApi(assembly, "A").Descriptor.Columns.Select(c => (c.Property, c.Column)).ToArray());
    }

    [Fact(DisplayName = "a variant's override takes the root's whole mapping: a [Numeric] shape declared on the root applies to it")]
    public void Overrides_take_the_root_shape()
    {
        var run = MappingGenerator.Run("""
            [SingleTable("f", "kind")] public abstract class R { public Guid Id { get; set; } [Numeric(10, 2)] public abstract decimal Price { get; set; } }
            [Variant("a")] public sealed class A : R { public override decimal Price { get; set; } }
            """);
        var assembly = run.Load();

        var price = new GeneratedApi(assembly, "A").Descriptor.Columns.Single(c => c.Property == "Price");

        Assert.Empty(run.Diagnostics);
        Assert.Equal((10, 2), (price.Precision, price.Scale));
        Assert.Equal(new GeneratedApi(assembly, "R").Descriptor.Columns.Single(c => c.Property == "Price"), price);
    }

    [Fact(DisplayName = "an override marked [NotAColumn] like its root member (and another library's attribute), and a root calculated field, build without a diagnostic")]
    public void Overrides_that_keep_the_root_mapping_build()
    {
        var run = MappingGenerator.Run("""
            [SingleTable("f", "kind")] public abstract class R
            {
                public Guid Id { get; set; }
                public string Text { get; set; } = "";
                [CalculatedLower(nameof(Text))] public string Low { get; set; } = "";
                [NotAColumn] public abstract string Note { get; set; }
            }
            public sealed class NoteAttribute : System.Attribute { }
            [Variant("a")] public sealed class A : R { [NotAColumn, Note] public override string Note { get; set; } = ""; }
            """);
        var assembly = run.Load();

        var a = new GeneratedApi(assembly, "A").Descriptor;

        Assert.Empty(run.Diagnostics);
        Assert.Equal(["id", "text", "kind"], a.ColumnNames);
        Assert.Equal(["Low"], a.Calculated.Select(c => c.Property));
    }

    [Fact(DisplayName = "a family keeps its navigations: references, collections and many-to-many build without a diagnostic")]
    public void Family_navigations_are_kept()
    {
        var run = MappingGenerator.Run("""
            using System.Collections.Generic;
            [Table("p")] public class P { public Guid Id { get; set; } }
            [Table("c")] public class C { public Guid Id { get; set; } public Guid RId { get; set; } public Guid BId { get; set; } [Reference(nameof(RId))] public R? Owner { get; set; } [Reference(nameof(BId))] public B? Bee { get; set; } }
            [Table("o")] public class O { public Guid Id { get; set; } }
            [SingleTable("f", "kind")] public abstract class R
            {
                public Guid Id { get; set; }
                public Guid PId { get; set; }
                [Reference(nameof(PId))] public P? Parent { get; set; }
                public List<C> Kids { get; set; } = [];
                [ManyToMany("f_o", "f_id", "o_id")] public List<O> Os { get; set; } = [];
            }
            [Variant("a")] public sealed class A : R { public Guid QId { get; set; } [Reference(nameof(QId))] public P? Other { get; set; } }
            [Variant("b")] public sealed class B : R { [Reference("BId")] public List<C> Bees { get; set; } = []; }
            """);

        run.Load();
        Assert.Contains("LoadKidsAsync", run.Generated);
        Assert.DoesNotContain("c.AId", run.Generated);
        Assert.Contains("c.BId == e.Id", run.Generated);
    }

    [Fact(DisplayName = "a property-level [Index] on the root is the root's: a variant inheriting it is not refused")]
    public void Inherited_property_indexes_are_kept()
    {
        var run = MappingGenerator.Run("""
            [SingleTable("f", "kind")] public abstract class R { public Guid Id { get; set; } [Index] public string Code { get; set; } = ""; }
            [Variant("a")] public sealed class A : R { }
            """);

        Assert.Equal("ix_f_code", Assert.Single(new GeneratedApi(run.Load(), "R").Descriptor.Indexes).Name);
    }

    [Fact(DisplayName = "an [Index] on the root of a family is kept: the root owns the table")]
    public void Root_indexes_are_kept()
    {
        var run = MappingGenerator.Run("""
            [SingleTable("f", "kind")] [Index("Code")] public abstract class R { public Guid Id { get; set; } public string Code { get; set; } = ""; }
            [Variant("a")] public sealed class A : R { }
            """);

        var index = Assert.Single(new GeneratedApi(run.Load(), "R").Descriptor.Indexes);
        Assert.Equal("ix_f_code", index.Name);
        Assert.Equal(["code"], index.Terms.Select(t => t.Column).ToArray());
    }

    [Fact(DisplayName = "a variant's own embedded leaf is read off the variant instance in the root's Values")]
    public void Variant_leaves_are_read_off_the_variant()
    {
        var run = MappingGenerator.Run("""
            public class Place { public string City { get; set; } = ""; }
            [SingleTable("f", "kind")] public abstract class R { public Guid Id { get; set; } }
            [Variant("a")] public sealed class A : R { [Embedded("at")] public Place? At { get; set; } }
            """);
        var root = new GeneratedApi(run.Load(), "R");
        var a = Activator.CreateInstance(root.Model("A"))!;

        Assert.Equal([null, "a"], root.Values(a).Skip(1).ToArray());
        Assert.Contains("global::Fixture.A v => v.At?.City", run.Generated);
    }

    [Fact(DisplayName = "variants whose class names collide dispatch to their disambiguated repositories")]
    public void Renamed_variants_dispatch_to_their_repositories()
    {
        var run = MappingGenerator.Run("""
            [SingleTable("f", "kind")] public abstract class R { public Guid Id { get; set; } }
            public static class A { [Variant("a")] public sealed class V : R { } }
            public static class B { [Variant("b")] public sealed class V : R { } }
            [Variant("c")] public sealed class C : R { }
            [Table("p")] public class P { public Guid Id { get; set; } }
            """);
        var root = new GeneratedApi(run.Load(), "R");
        using var reader = Kind("b");

        Assert.Equal("Fixture.B+V", root.Map(reader).GetType().FullName);
        Assert.Contains("\"c\" => COrm.Map(r)", run.Generated);
    }

    [Fact(DisplayName = "a family next to a declared foreign key keeps the schema baseline: its variants share the root's table")]
    public void Families_beside_foreign_keys_keep_the_baseline()
    {
        var run = MappingGenerator.Run(Model + """

            [Table("m2_fk_parents")] public class FkParent { [Key] public Guid Id { get; set; } }
            [Table("m2_fk_children")] public class FkChild
            {
                [Key] public Guid Id { get; set; }
                public Guid? ParentId { get; set; }
                [Reference(nameof(ParentId))] [ForeignKey("fk_m2_child_parent", Neemle.OrmLite.Nodes.ReferentialAction.SetNull)] public FkParent? Parent { get; set; }
            }
            """);

        var assembly = run.Load();
        var migrations = assembly.GetType("Neemle.OrmLite.Generated." + run.Output.AssemblyName + "Migrations", throwOnError: true)!;

        var contributions = (MigrationContribution[])migrations.GetField("Contributions")!.GetValue(null)!;

        Assert.NotEmpty(contributions);
    }

    [Fact(DisplayName = "a family table is not a second managed table: ORMLITE027 stays quiet, and still fires for two plain tables")]
    public void Duplicate_table_audit_is_unchanged()
    {
        Assert.DoesNotContain("ORMLITE027", Run.Ids);

        var plain = MappingGenerator.Run("[Table(\"t\")] public class A { public Guid Id { get; set; } } [Table(\"t\")] public class B { public Guid Id { get; set; } }");

        Assert.Contains("ORMLITE027", plain.Ids);
    }

    private static DataTableReader Kind(string kind)
    {
        var table = new DataTable();
        table.Columns.Add("id", typeof(Guid));
        table.Columns.Add("kind", typeof(string));
        table.Rows.Add(Guid.Empty, kind);
        var reader = table.CreateDataReader();
        reader.Read();
        return reader;
    }

    private static DataTableReader Row(string kind, object address, object segments)
    {
        var table = new DataTable();
        table.Columns.Add("id", typeof(Guid));
        table.Columns.Add("body", typeof(string));
        table.Columns.Add("address", typeof(string));
        table.Columns.Add("segments", typeof(int));
        table.Columns.Add("kind", typeof(string));
        table.Rows.Add(Guid.Empty, "b", address, segments, kind);
        var reader = table.CreateDataReader();
        reader.Read();
        return reader;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_refused_variant_pair_keeps_unrelated_foreign_keys(bool variantOwnsPair)
    {
        const string variantOwner = """
            public Guid? DetailId { get; set; }

            [OneToOne(nameof(DetailId), nameof(global::Fixture.Detail.Revision))]
            [ForeignKey("fk_refused_pair", ReferentialAction.Restrict)]
            [OneToOneUnique("uq_refused_pair")]
            public Detail? Detail { get; set; }
            """;
        const string detailOwner = """
            public Guid? RevisionId { get; set; }

            [OneToOne(nameof(RevisionId), nameof(global::Fixture.Revision.Detail))]
            [ForeignKey("fk_refused_pair", ReferentialAction.Restrict)]
            [OneToOneUnique("uq_refused_pair")]
            public Revision? Revision { get; set; }
            """;
        var variantRelationship = variantOwnsPair ? variantOwner
            : "[InverseOneToOne(nameof(global::Fixture.Detail.Revision))] public Detail? Detail { get; set; }";
        var detailRelationship = variantOwnsPair
            ? "[InverseOneToOne(nameof(global::Fixture.Revision.Detail))] public Revision? Revision { get; set; }"
            : detailOwner;
        var run = MappingGenerator.Run($$"""
            using Neemle.OrmLite.Nodes;

            [SingleTable("editions", "edition_kind")]
            public abstract class Edition { [Key] public Guid Id { get; set; } }

            [Variant("revision")]
            public sealed class Revision : Edition
            {
                {{variantRelationship}}
            }

            [Table("categories")]
            public class Category { [Key] public Guid Id { get; set; } }

            [Table("details")]
            public class Detail
            {
                [Key] public Guid Id { get; set; }
                public Guid? CategoryId { get; set; }

                [Reference(nameof(CategoryId))]
                [ForeignKey("fk_detail_category", ReferentialAction.SetNull)]
                public Category? Category { get; set; }

                {{detailRelationship}}
            }
            """);

        var error = Assert.Single(run.Diagnostics);
        Assert.Equal("ORMLITE055", error.Id);
        Assert.Equal(Microsoft.CodeAnalysis.DiagnosticSeverity.Error, error.Severity);
        Assert.Contains("'Revision' is part of a single-table family", error.GetMessage());
        Assert.Equal("Revision", error.Location.SourceTree!.GetText().ToString(error.Location.SourceSpan));
        Assert.Contains("fk_detail_category", run.Generated);
        Assert.DoesNotContain("fk_refused_pair", run.Generated);
        Assert.DoesNotContain("uq_refused_pair", run.Generated);
        Assert.DoesNotContain(run.Output.GetDiagnostics(),
            diagnostic => diagnostic.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error);
    }

    [Fact]
    public void A_refused_embedded_override_keeps_the_unrelated_unsupported_member_error()
    {
        var run = MappingGenerator.Run("""
            public sealed class Stop { public string City { get; set; } = ""; }
            public sealed class CustomValue { public int Number { get; set; } }

            [SingleTable("trips", "kind")]
            public abstract class Trip
            {
                [Key] public Guid Id { get; set; }
                [Embedded("origin")] public virtual Stop Origin { get; set; } = new();
            }

            [Variant("local")]
            public sealed class LocalTrip : Trip
            {
                public override Stop Origin { get; set; } = new();
                public CustomValue Extra { get; set; } = new();
            }
            """);

        Assert.Collection(run.Diagnostics.OrderBy(d => d.Location.SourceSpan.Start),
            error =>
            {
                Assert.Equal("ORMLITE055", error.Id);
                Assert.Equal(Microsoft.CodeAnalysis.DiagnosticSeverity.Error, error.Severity);
                Assert.Contains("declares 'Origin' again", error.GetMessage(), StringComparison.Ordinal);
                Assert.Equal("LocalTrip", error.Location.SourceTree!.GetText().ToString(error.Location.SourceSpan));
            },
            error =>
            {
                Assert.Equal("ORMLITE001", error.Id);
                Assert.Equal(Microsoft.CodeAnalysis.DiagnosticSeverity.Error, error.Severity);
                Assert.Contains("'LocalTrip.Extra'", error.GetMessage(), StringComparison.Ordinal);
                Assert.Equal("Extra", error.Location.SourceTree!.GetText().ToString(error.Location.SourceSpan));
            });
    }

    private const string InvalidForeignKeyAndMigration = """
        using Neemle.OrmLite.Nodes;

        [SingleTable("targets", "kind")]
        public abstract class Target { [Key] public Guid Id { get; set; } }

        [Variant("child")]
        public sealed class ChildTarget : Target { }

        [Table("samples")]
        public class Sample
        {
            [Key] public Guid Id { get; set; }
            public Guid? TargetId { get; set; }

            [Reference(nameof(TargetId))]
            [ForeignKey("", ReferentialAction.Restrict)]
            public Target? Target { get; set; }
        }

        [Migration("0001_invalid", default)]
        public sealed class InvalidMigration : Migration
        {
            public override void Up(MigrationBuilder builder) => builder.Raw("postgres", "SELECT 1");
        }
        """;

    [Fact]
    public void A_withheld_foreign_key_schema_still_reports_authored_migration_errors()
    {
        var result = MappingGenerator.Run(InvalidForeignKeyAndMigration);
        var foreignKey = result.Single("ORMLITE035");
        var migration = result.Single("ORMLITE006");
        Assert.Contains("'samples.Target': InvalidName", foreignKey.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("0001_invalid", migration.GetMessage(), StringComparison.Ordinal);
        Assert.Equal(2, result.Diagnostics.Length);
        Assert.DoesNotContain("class " + result.Output.AssemblyName + "Schema", result.Generated,
            StringComparison.Ordinal);
        Assert.DoesNotContain("class " + result.Output.AssemblyName + "Migrations", result.Generated,
            StringComparison.Ordinal);
        Assert.DoesNotContain("class OrmMigrationsInit", result.Generated, StringComparison.Ordinal);
        Assert.DoesNotContain(result.Output.GetDiagnostics(),
            diagnostic => diagnostic.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error);
    }
}
