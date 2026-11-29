using System.Data;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Tests.Unit.Mapping;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Embedded;

public sealed class EmbeddedGeneratorTests
{
    private const string Model = """
        public class Address
        {
            public string Street { get; set; } = "";
            public string? City { get; init; }
            public int Zip { get; set; }
            public string Display => Street + City;
        }

        [Table("customers")]
        public class Customer
        {
            [Key] public Guid Id { get; set; }
            public string Name { get; set; } = "";
            [Embedded("home")] public Address Home { get; set; } = new();
            [Embedded("work")] public Address? Work { get; set; }
        }
        """;

    private static readonly MappingGenerator Run = MappingGenerator.Run(Model);

    [Fact(DisplayName = "each scalar leaf of an embedded class is a prefix_leaf column of the owning table")]
    public void Leaves_are_prefixed_columns()
    {
        var api = new GeneratedApi(Run.Load(), "Customer");

        var columns = api.Descriptor.Columns.Select(c => (c.Property, c.Column, c.Type, c.Nullable)).ToArray();

        Assert.Equal(
            [
                ("Id", "id", ColumnType.Uuid, false), ("Name", "name", ColumnType.Text, false),
                ("Home.Street", "home_street", ColumnType.Text, false), ("Home.City", "home_city", ColumnType.Text, true),
                ("Home.Zip", "home_zip", ColumnType.Int32, false), ("Work.Street", "work_street", ColumnType.Text, true),
                ("Work.City", "work_city", ColumnType.Text, true), ("Work.Zip", "work_zip", ColumnType.Int32, true),
            ],
            columns);
    }

    [Fact(DisplayName = "Values reads every leaf and writes NULL for each leaf of a null embedded object")]
    public void Values_flatten_the_objects()
    {
        var api = new GeneratedApi(Run.Load(), "Customer");
        var customer = Activator.CreateInstance(api.Model("Customer"))!;
        var home = api.Model("Customer").GetProperty("Home")!.GetValue(customer)!;
        home.GetType().GetProperty("Street")!.SetValue(home, "Main 1");
        home.GetType().GetProperty("Zip")!.SetValue(home, 42);

        var values = api.Values(customer);

        Assert.Equal(["Main 1", null, 42, null, null, null], values.Skip(2).ToArray());
    }

    [Fact(DisplayName = "Map builds each embedded object from its own columns and reads all-NULL leaves as null")]
    public void Map_builds_the_objects()
    {
        var api = new GeneratedApi(Run.Load(), "Customer");
        using var reader = Row(("Main 1", DBNull.Value, 7), (DBNull.Value, DBNull.Value, DBNull.Value));

        var customer = api.Map(reader);

        dynamic built = customer;
        Assert.Equal("Main 1", (string)built.Home.Street);
        Assert.Null((string?)built.Home.City);
        Assert.Equal(7, (int)built.Home.Zip);
        Assert.Null((object?)built.Work);
    }

    [Fact(DisplayName = "a non-nullable embedded object is present with all-NULL leaves, and holding null is an ArgumentException")]
    public void Non_nullable_containers_are_always_present()
    {
        var api = new GeneratedApi(Run.Load(), "Customer");
        using var reader = Row(("Main 1", DBNull.Value, 0), (DBNull.Value, DBNull.Value, DBNull.Value));
        dynamic built = api.Map(reader);
        var customer = Activator.CreateInstance(api.Model("Customer"))!;
        api.Model("Customer").GetProperty("Home")!.SetValue(customer, null);

        var refused = Assert.Throws<System.Reflection.TargetInvocationException>(() => api.Values(customer)).InnerException;

        Assert.Null((string?)built.Home.City);
        Assert.Equal(
            "the [Embedded] property 'Home' is not nullable but holds null; assign an object, or declare the property "
            + "nullable to store a null object as NULL leaves. (Parameter 'Home')",
            Assert.IsType<ArgumentException>(refused).Message);
    }

    [Theory(DisplayName = "a required member of an embedded class builds when it is a scalar leaf or a constructor sets it")]
    [InlineData("public class V { public required int A { get; set; } }")]
    [InlineData("public class V { [System.Diagnostics.CodeAnalysis.SetsRequiredMembers] public V() { } public required int Token; public int A { get; set; } }")]
    public void Settable_required_members_build(string valueType)
    {
        var run = MappingGenerator.Run(valueType + " [Table(\"t\")] public class T { public Guid Id { get; set; } [Embedded(\"p\")] public V? P { get; set; } }");

        run.Load();
        Assert.Empty(run.Diagnostics);
    }

    [Fact(DisplayName = "a nullable embedded object with one leaf set is present, its other leaves stay null")]
    public void Map_keeps_a_partly_null_object()
    {
        var api = new GeneratedApi(Run.Load(), "Customer");
        using var reader = Row(("Main 1", "Kyiv", 7), ("Side 2", DBNull.Value, 9));

        dynamic built = api.Map(reader);

        Assert.Equal("Side 2", (string)built.Work.Street);
        Assert.Null((string?)built.Work.City);
        Assert.Equal("Kyiv", (string)built.Home.City);
    }

    [Fact(DisplayName = "an init-only or required embedded property is built in the object initializer")]
    public void Init_only_containers_are_built_in_the_initializer()
    {
        var run = MappingGenerator.Run("""
            public class Money { public decimal Amount { get; set; } public string Currency { get; set; } = ""; }

            [Table("prices")]
            public class Price
            {
                public Guid Id { get; init; }
                [Embedded("net")] public required Money Net { get; init; }
            }
            """);
        var api = new GeneratedApi(run.Load(), "Price");
        var table = new DataTable();
        table.Columns.Add("id", typeof(Guid));
        table.Columns.Add("net_amount", typeof(decimal));
        table.Columns.Add("net_currency", typeof(string));
        table.Rows.Add(Guid.Empty, 1.5m, "EUR");
        using var reader = table.CreateDataReader();
        reader.Read();

        dynamic built = api.Map(reader);

        Assert.Equal(1.5m, (decimal)built.Net.Amount);
        Assert.Equal("EUR", (string)built.Net.Currency);
    }

    [Fact(DisplayName = "a required embedded property is set in the initializer, or after a [SetsRequiredMembers] constructor")]
    public void Required_containers_follow_the_constructor()
    {
        var run = MappingGenerator.Run("""
            public class Money { public decimal Amount { get; set; } }
            [Table("a")] public class A { public Guid Id { get; set; } [Embedded("m")] public required Money M { get; set; } }
            [Table("b")] public class B
            {
                [System.Diagnostics.CodeAnalysis.SetsRequiredMembers] public B() { }
                public Guid Id { get; set; }
                [Embedded("m")] public required Money M { get; set; } = new();
            }
            """);
        run.Load();

        Assert.Contains("M = new global::Fixture.Money", run.Generated);
        Assert.Contains("e.M = new global::Fixture.Money", run.Generated);
    }

    [Theory(DisplayName = "an embedded declaration the generated code cannot build is generator error ORMLITE050")]
    [InlineData("public class V { public int A { get; set; } }", "[Embedded(\" \")] public V P { get; set; } = new();", "non-empty column prefix")]
    [InlineData("public class V { public int A { get; set; } }", "[Embedded(null!)] public V P { get; set; } = new();", "non-empty column prefix")]
    [InlineData("public struct V { public int A { get; set; } }", "[Embedded(\"p\")] public V P { get; set; }", "not a concrete class")]
    [InlineData("public abstract class V { public int A { get; set; } }", "[Embedded(\"p\")] public V? P { get; set; }", "not a concrete class")]
    [InlineData("public class V { public V(int a) { } public int A { get; set; } }", "[Embedded(\"p\")] public V? P { get; set; }", "not a concrete class")]
    [InlineData("public class V { public int[] A { get; set; } = []; }", "[Embedded(\"p\")] public V P { get; set; } = new();", "is not a scalar column type")]
    [InlineData("public class V { public int A { get; private set; } }", "[Embedded(\"p\")] public V P { get; set; } = new();", "set accessor is private")]
    [InlineData("public class V { public int A { get; set; } }", "[Embedded(\"p\")] public V P { get; private set; } = new();", "set accessor is private")]
    [InlineData("public class B { public required int Token; } public class V : B { public int A { get; set; } }", "[Embedded(\"p\")] public V? P { get; set; }", "its member 'Token' is required")]
    [InlineData("public class V { public required int[] Codes { get; set; } = []; public int A { get; set; } }", "[Embedded(\"p\")] public V? P { get; set; }", "is not a scalar column type")]
    [InlineData("public class V<X> { public int A { get; set; } }", "[Embedded(\"p\")] public V<string> P { get; set; } = new();", "its type 'Fixture.V<string>' is generic")]
    [InlineData("", "[Embedded(\"p\")] public int[] P { get; set; } = [];", "not a concrete class")]
    [InlineData("public class V { [Key] public int A { get; set; } }", "[Embedded(\"p\")] public V? P { get; set; }", "its leaf 'A' carries [Key], which a leaf of an embedded class does not take")]
    [InlineData("public class V { public string A { get; set; } = \"\"; [CalculatedLower(nameof(A))] public string B { get; set; } = \"\"; }", "[Embedded(\"p\")] public V? P { get; set; }", "its leaf 'B' carries [CalculatedLower]")]
    [InlineData("public class V { public int A { get; set; } }", "[Embedded(\"p\"), JsonColumn] public V P { get; set; } = new();", "it is also [JsonColumn]; a property is either embedded (one column per leaf) or one JSON column, so keep one of the two attributes")]
    [InlineData("public class V { public int A { get; set; } }", "[JsonColumn, Embedded(\"p\")] public V? P { get; set; }", "it is also [JsonColumn]")]
    public void Unbuildable_declarations_are_errors(string valueType, string property, string reason)
    {
        var run = MappingGenerator.Run(valueType + " [Table(\"t\")] public class T { public Guid Id { get; set; } " + property + " }");

        var error = run.Single("ORMLITE050");

        Assert.Equal(Microsoft.CodeAnalysis.DiagnosticSeverity.Error, error.Severity);
        Assert.Contains("'T.P'", error.GetMessage());
        Assert.Contains(reason, error.GetMessage());
    }

    [Theory(DisplayName = "an embedded class of another assembly is judged from the entity's assembly: what it cannot reach is ORMLITE050")]
    [InlineData("public class V { protected internal V() { } public int A { get; set; } }", "the parameterless constructor of 'Library.V' is not accessible from this assembly")]
    [InlineData("public class V { public int A { get; protected internal set; } }", "set accessor is not accessible")]
    [InlineData("public class V { public int A { protected internal get; set; } }", "get accessor is not accessible")]
    public void Referenced_classes_are_judged_from_the_entity(string library, string reason)
    {
        var run = MappingGenerator.Run("[Table(\"t\")] public class T { public Guid Id { get; set; } [Embedded(\"p\")] public Library.V? P { get; set; } }", library);

        var error = run.Single("ORMLITE050");

        Assert.Equal(Microsoft.CodeAnalysis.DiagnosticSeverity.Error, error.Severity);
        Assert.Contains("'T.P'", error.GetMessage());
        Assert.Contains(reason, error.GetMessage());
    }

    [Fact(DisplayName = "an embedded class of another assembly is built by its accessible constructor, which also decides its required members")]
    public void Referenced_classes_use_the_accessible_constructor()
    {
        const string entity = "[Table(\"t\")] public class T { public Guid Id { get; set; } [Embedded(\"p\")] public Library.V? P { get; set; } }";
        const string hidden = "[System.Diagnostics.CodeAnalysis.SetsRequiredMembers] protected internal V() { } public V(int unused = 0) { }";
        var plain = MappingGenerator.Run(entity, "public class V { " + hidden + " public int A { get; set; } }");
        var required = MappingGenerator.Run(entity, "public class V { " + hidden + " public required int Token; public int A { get; set; } }");

        Assert.Empty(plain.Diagnostics);
        Assert.Equal(["id", "p_a"], new GeneratedApi(plain.Load(), "T").Descriptor.ColumnNames);
        Assert.Contains("its member 'Token' is required", required.Single("ORMLITE050").GetMessage());
    }

    [Fact(DisplayName = "an embedded class with internal members maps in its own assembly, and a public one maps from another")]
    public void Reachable_classes_map()
    {
        var local = MappingGenerator.Run("public class V { internal V() { } public int A { internal get; internal set; } } [Table(\"t\")] public class T { public Guid Id { get; set; } [Embedded(\"p\")] public V? P { get; set; } }");
        var referenced = MappingGenerator.Run("[Table(\"t\")] public class T { public Guid Id { get; set; } [Embedded(\"p\")] public Library.V? P { get; set; } }",
            "public class V { public int A { get; set; } }");

        Assert.Empty(local.Diagnostics);
        Assert.Empty(referenced.Diagnostics);
        Assert.Equal(["id", "p_a"], new GeneratedApi(referenced.Load(), "T").Descriptor.ColumnNames);
    }

    [Fact(DisplayName = "a leaf takes [Column], [Numeric] and another library's attributes, and [NotAColumn] leaves a property of the class out")]
    public void Leaf_attributes_shape_the_columns()
    {
        var run = MappingGenerator.Run("""
            public sealed class NoteAttribute : System.Attribute { }
            public class V { [Column("town"), Note] public string City { get; set; } = ""; [Numeric(10, 2)] public decimal Fee { get; set; } [NotAColumn] public string Note { get; set; } = ""; }
            [Table("t")] public class T { public Guid Id { get; set; } [Embedded("p")] public V? P { get; set; } }
            """);
        var columns = new GeneratedApi(run.Load(), "T").Descriptor.Columns;

        Assert.Empty(run.Diagnostics);
        Assert.Equal([("p_town", 0, 0), ("p_fee", 10, 2)], columns.Skip(1).Select(c => (c.Column, c.Precision, c.Scale)));
    }

    [Fact(DisplayName = "an entity-level [Index] names an embedded leaf by Container.Leaf and indexes its prefixed column")]
    public void Entity_indexes_name_leaves()
    {
        var run = MappingGenerator.Run("""
            public class Address { public string? City { get; set; } }
            [Table("t")] [Index("Home.City", "Name", Unique = true)]
            public class T { public Guid Id { get; set; } public string Name { get; set; } = ""; [Embedded("home")] public Address Home { get; set; } = new(); }
            """);

        var index = Assert.Single(new GeneratedApi(run.Load(), "T").Descriptor.Indexes);

        Assert.Equal(("ix_t_home_city_name", true), (index.Name, index.Unique));
        Assert.Equal(["home_city", "name"], index.Terms.Select(t => t.Column).ToArray());
    }

    [Theory(DisplayName = "an index term that is no property or column names the embedded leaf whose column it matches but for case")]
    [InlineData("home_City", "'home_City' is not a property or column of the entity; the embedded leaf of column 'home_city' is named 'Home.City'")]
    [InlineData("Nothing", "'Nothing' is not a property or column of the entity")]
    public void Index_terms_name_the_leaf(string term, string message)
    {
        var run = MappingGenerator.Run("public class Address { public string? City { get; set; } } [Table(\"t\")] [Index(\"" + term
            + "\")] public class T { public Guid Id { get; set; } [Embedded(\"home\")] public Address Home { get; set; } = new(); }");

        var text = run.Single("ORMLITE020").GetMessage();

        Assert.Contains(message, text);
        Assert.Equal(term == "home_City", text.Contains("embedded leaf", StringComparison.Ordinal));
    }

    [Theory(DisplayName = "an [Index] on an embedded property or on a leaf of its class is generator error ORMLITE054")]
    [InlineData("public class V { [Index] public int A { get; set; } }", "[Embedded(\"p\")] public V P { get; set; } = new();", "[Index] on 'V.A' is not read", "[Index(\"P.A\")] on 'T'")]
    [InlineData("public class V { public int A { get; set; } }", "[Embedded(\"p\")] [Index] public V P { get; set; } = new();", "[Index] on embedded property 'T.P' is not read", "[Index(\"P.Leaf\")]")]
    public void Embedded_property_indexes_are_errors(string valueType, string property, string reason, string advice)
    {
        var run = MappingGenerator.Run(valueType + " [Table(\"t\")] public class T { public Guid Id { get; set; } " + property + " }");

        var error = run.Single("ORMLITE054");

        Assert.Equal(Microsoft.CodeAnalysis.DiagnosticSeverity.Error, error.Severity);
        Assert.Contains(reason, error.GetMessage());
        Assert.Contains(advice, error.GetMessage());
    }

    [Fact(DisplayName = "an embedded leaf column that another column already has is generator error ORMLITE051")]
    public void Column_collisions_are_errors()
    {
        var run = MappingGenerator.Run("""
            public class V { public int Zip { get; set; } }
            [Table("t")] public class T
            {
                public Guid Id { get; set; }
                [Column("HOME_ZIP")] public int Other { get; set; }
                [Embedded("home")] public V Home { get; set; } = new();
                [Embedded("work")] public V Work { get; set; } = new();
            }
            """);

        var error = run.Single("ORMLITE051");

        Assert.Contains("'home_zip'", error.GetMessage(), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Other, Home.Zip", error.GetMessage());
    }

    [Fact(DisplayName = "two scalar properties that share a column, with no embedding, keep the earlier behaviour")]
    public void Scalar_duplicates_are_not_reported_here()
    {
        var run = MappingGenerator.Run("""
            [Table("t")] public class T
            {
                public Guid Id { get; set; }
                [Column("x")] public int A { get; set; }
                [Column("x")] public int B { get; set; }
            }
            """);

        Assert.DoesNotContain("ORMLITE051", run.Ids);
    }

    private static DataTableReader Row((object, object, object) home, (object, object, object) work)
    {
        var table = new DataTable();
        foreach (var name in new[] { "id", "name", "home_street", "home_city", "home_zip", "work_street", "work_city", "work_zip" })
            table.Columns.Add(name, name.EndsWith("zip", StringComparison.Ordinal) ? typeof(int) : name == "id" ? typeof(Guid) : typeof(string));
        table.Rows.Add(Guid.Empty, "n", home.Item1, home.Item2, home.Item3, work.Item1, work.Item2, work.Item3);
        var reader = table.CreateDataReader();
        reader.Read();
        return reader;
    }
}
