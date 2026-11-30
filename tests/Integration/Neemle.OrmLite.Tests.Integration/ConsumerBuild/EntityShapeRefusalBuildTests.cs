namespace Neemle.OrmLite.Tests.Integration.ConsumerBuild;

// The entity-shape refusals M2 changed, as a package consumer meets them in a real `dotnet build` of the packed library
// (TL ruling f6938f06, section 2b): a type the generated code cannot build (ORMLITE024), a calculated field's read alias
// (ORMLITE023), an index term naming no property (ORMLITE020) and a [JsonColumn] with no codec bound (ORMLITE044). Each
// build fails with the error at the fixture's own token and writes no assembly.
public sealed class EntityShapeRefusalBuildTests
{
    internal static readonly Dictionary<string, ConsumerBuild.Refusal> Rows = new()
    {
        ["a static entity"] = new("ORMLITE024", ["Entity 'Settings' cannot be built by the generated code: it is a static class"], """
            [Table("settings")]
            public static class /*@*/Settings
            {
                public static Guid Id { get; set; }
            }
            """),
        ["an entity with ambiguous constructors"] = new("ORMLITE024", ["more than one constructor can be called without arguments and none is parameterless"], """
            [Table("orders")]
            public class /*@*/Order
            {
                public Order(int rank = 0) { }

                public Order(string name = "") { }

                public Guid Id { get; set; }
            }
            """),
        ["an entity without a usable constructor"] = new("ORMLITE024", ["it has no accessible constructor that can be called without arguments"], """
            [Table("orders")]
            public class /*@*/Order
            {
                private Order() { }

                public Guid Id { get; set; }

                public static Order Create() => new();
            }
            """),
        ["a read alias that is a column"] = new("ORMLITE023", ["a calculated field needs a distinct nonempty read alias"], """
            [Table("orders")]
            public class Order
            {
                public Guid Id { get; set; }

                public string Code { get; set; } = "";

                [CalculatedLower(nameof(Code))] [Column("code")] public string /*@*/Low { get; set; } = "";
            }
            """),
        ["a read alias that another calculated field has"] = new("ORMLITE023", ["a calculated field needs a distinct nonempty read alias"], """
            [Table("orders")]
            public class Order
            {
                public Guid Id { get; set; }

                public string Code { get; set; } = "";

                [CalculatedLower(nameof(Code))] [Column("code_low")] public string Low { get; set; } = "";

                [CalculatedLower(nameof(Code))] [Column("CODE_LOW")] public string /*@*/Lower { get; set; } = "";
            }
            """),
        ["an empty read alias"] = new("ORMLITE023", ["a calculated field needs a distinct nonempty read alias"], """
            [Table("orders")]
            public class Order
            {
                public Guid Id { get; set; }

                public string Code { get; set; } = "";

                [CalculatedLower(nameof(Code))] [Column(" ")] public string /*@*/Low { get; set; } = "";
            }
            """),
        ["an index term naming no property"] = new("ORMLITE020", ["'Town' is not a property or column of the entity"], """
            public class Address
            {
                public string City { get; set; } = "";
            }

            [Table("customers")] [/*@*/Index("Town")]
            public class Customer
            {
                public Guid Id { get; set; }

                [Embedded("home")] public Address Home { get; set; } = new();
            }
            """),
        ["an index term naming an embedded leaf by its column"] = new("ORMLITE020", ["the embedded leaf of column 'home_city' is named 'Home.City'"], """
            public class Address
            {
                public string City { get; set; } = "";
            }

            [Table("customers")] [/*@*/Index("HOME_CITY")]
            public class Customer
            {
                public Guid Id { get; set; }

                [Embedded("home")] public Address Home { get; set; } = new();
            }
            """),
        ["JSON columns without a codec"] = new("ORMLITE044", ["'Order.Layout' is marked [JsonColumn], but no JSON codec is bound", "'Kanban.Layout' is marked [JsonColumn], but no JSON codec is bound"], """
            public class Layout
            {
                public int Columns { get; set; }
            }

            [Table("orders")]
            public class /*@*/Order
            {
                public Guid Id { get; set; }

                [JsonColumn] public Layout? Layout { get; set; }
            }

            [SingleTable("boards", "kind")]
            public abstract class Board
            {
                public Guid Id { get; set; }
            }

            [Variant("kanban")]
            public sealed class /*@*/Kanban : Board
            {
                [JsonColumn] public Layout? Layout { get; set; }
            }
            """),
    };

    [SkippableFact]
    public void A_set_null_foreign_key_on_a_required_column_withholds_schema_and_migrations()
    {
        Skip.IfNot(ConsumerBuild.Available, ConsumerBuild.PackagesVariable + " is not set");
        var result = ConsumerBuild.Build("""
            using Neemle.OrmLite.Nodes;

            [Table("customers")]
            public class Customer
            {
                [Key] public Guid Id { get; set; }
            }

            [Table("shipments")]
            public class Shipment
            {
                [Key] public Guid Id { get; set; }
                public Guid CustomerId { get; set; }

                [Reference(nameof(CustomerId))]
                [/*@*/ForeignKey("fk_shipments_customer", ReferentialAction.SetNull)]
                public Customer? Customer { get; set; }
            }
            """);
        result.AssertRefused("ORMLITE035",
            "Foreign key on 'shipments.Customer': NonNullableSetNull. The generated schema baseline is withheld.");

        var generated = result.ReadGeneratedSources();
        Assert.Contains("class ShipmentOrm", generated, StringComparison.Ordinal);
        Assert.DoesNotContain("class ConsumerSchema", generated, StringComparison.Ordinal);
        Assert.DoesNotContain("class ConsumerMigrations", generated, StringComparison.Ordinal);
        Assert.DoesNotContain("class OrmMigrationsInit", generated, StringComparison.Ordinal);
    }

    [SkippableFact]
    public void A_reference_to_a_view_withholds_the_loader_and_keeps_schema_and_migrations()
    {
        Skip.IfNot(ConsumerBuild.Available, ConsumerBuild.PackagesVariable + " is not set");
        var result = ConsumerBuild.Build("""
            [View("dispatch_snapshots")]
            public class DispatchSnapshot
            {
                [Key] public Guid Id { get; set; }
            }

            [Table("deliveries")]
            public class /*@*/Delivery
            {
                [Key] public Guid Id { get; set; }
                public Guid? SnapshotId { get; set; }

                [Reference(nameof(SnapshotId))]
                public DispatchSnapshot? Snapshot { get; set; }
            }
            """);
        result.AssertRefused("ORMLITE026",
            "Navigation 'Delivery.Snapshot' cannot be loaded: 'DispatchSnapshot' is a view, "
            + "which has no get by key to load it with. No LoadSnapshotAsync is generated for it.");

        var generated = result.ReadGeneratedSources();
        Assert.Contains("class DeliveryOrm", generated, StringComparison.Ordinal);
        Assert.DoesNotContain("LoadSnapshotAsync", generated, StringComparison.Ordinal);
        Assert.Contains("class ConsumerSchema", generated, StringComparison.Ordinal);
        Assert.Contains("class ConsumerMigrations", generated, StringComparison.Ordinal);
        Assert.Contains("class OrmMigrationsInit", generated, StringComparison.Ordinal);
    }

    private const string ForeignKeySchemaWithInvalidTable = """
        using Neemle.OrmLite.Nodes;

        [Table(" ")]
        public class /*@*/InvalidTable
        {
            [Key] public Guid Id { get; set; }
        }

        [Table("customers")]
        public class Customer
        {
            [Key] public Guid Id { get; set; }
        }

        [Table("shipments")]
        public class Shipment
        {
            [Key] public Guid Id { get; set; }
            public Guid CustomerId { get; set; }

            [Reference(nameof(CustomerId))]
            [ForeignKey("fk_shipments_customer", ReferentialAction.Restrict)]
            public Customer? Customer { get; set; }
        }
        """;

    [SkippableFact]
    public void An_invalid_table_in_a_foreign_key_schema_withholds_schema_and_migrations()
    {
        Skip.IfNot(ConsumerBuild.Available, ConsumerBuild.PackagesVariable + " is not set");
        var result = ConsumerBuild.Build(ForeignKeySchemaWithInvalidTable);
        result.AssertRefused("ORMLITE035",
            "Foreign key on '<invalid>.<schema>': InvalidName or ConflictingDeclaration. "
            + "The generated schema baseline is withheld.");
        Assert.DoesNotContain("error CS", result.Output, StringComparison.Ordinal);

        var generated = result.ReadGeneratedSources();
        Assert.Contains("class CustomerOrm", generated, StringComparison.Ordinal);
        Assert.Contains("class ShipmentOrm", generated, StringComparison.Ordinal);
        Assert.DoesNotContain("class ConsumerSchema", generated, StringComparison.Ordinal);
        Assert.DoesNotContain("class ConsumerMigrations", generated, StringComparison.Ordinal);
        Assert.DoesNotContain("class OrmMigrationsInit", generated, StringComparison.Ordinal);
    }

    public static TheoryData<string> Cases => [.. Rows.Keys];

    [SkippableTheory]
    [MemberData(nameof(Cases))]
    public void An_entity_shape_the_generator_refuses_fails_the_consumer_build(string shape)
    {
        Skip.IfNot(ConsumerBuild.Available, ConsumerBuild.PackagesVariable + " is not set");
        Rows[shape].AssertRefused();
    }
}
