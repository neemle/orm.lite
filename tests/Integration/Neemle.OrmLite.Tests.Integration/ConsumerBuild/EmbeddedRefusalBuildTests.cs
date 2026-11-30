namespace Neemle.OrmLite.Tests.Integration.ConsumerBuild;

// Each refusal of an [Embedded] property (EmbeddedReader: ORMLITE050 shape, ORMLITE051 collision, ORMLITE054 leaf index)
// as a package consumer meets it: a real `dotnet build` of the packed library fails with the error at the property or
// leaf it names and writes no assembly (TL ruling f6938f06, section 2b).
public sealed class EmbeddedRefusalBuildTests
{
    private const string Shape = "ORMLITE050";

    private const string Address = """
        public class Address
        {
            public string City { get; set; } = "";

            public string Street { get; set; } = "";
        }

        """;

    private static string Customer(string property) => $$"""
        [Table("customers")]
        public class Customer
        {
            public Guid Id { get; set; }

            {{property}}
        }

        """;

    internal static readonly Dictionary<string, ConsumerBuild.Refusal> Rows = new()
    {
        ["an embedded array"] = new(Shape, ["its type 'int[]' is not a concrete class with a parameterless constructor"],
            Customer("[Embedded(\"codes\")] public int[] /*@*/Codes { get; set; } = [];")),
        ["an embedded property that is also a JSON column"] = new(Shape, ["it is also [JsonColumn]"],
            Address + Customer("[Embedded(\"home\")] [JsonColumn] public Address /*@*/Home { get; set; } = new();")),
        ["an embedded property without a prefix"] = new(Shape, ["[Embedded] needs a non-empty column prefix"],
            Address + Customer("[Embedded(\" \")] public Address /*@*/Home { get; set; } = new();")),
        ["an embedded property with a null prefix"] = new(Shape, ["[Embedded] needs a non-empty column prefix"],
            Address + Customer("[Embedded(null!)] public Address /*@*/Home { get; set; } = new();")),
        ["an embedded property the generated code cannot set"] = new(Shape, ["Embedded property 'Customer.Home' cannot be mapped: its set accessor is private"],
            Address + Customer("[Embedded(\"home\")] public Address /*@*/Home { get; private set; } = new();")),
        ["an embedded generic class"] = new(Shape, ["<int>' is generic; an embedded class is a non-generic class"], """
            public class Box<T>
            {
                public T? Value { get; set; }
            }

            """ + Customer("[Embedded(\"box\")] public Box<int> /*@*/Box { get; set; } = new();")),
        ["an embedded struct"] = new(Shape, ["is not a concrete class with a parameterless constructor"], """
            public struct Point
            {
                public int X { get; set; }
            }

            """ + Customer("[Embedded(\"at\")] public Point /*@*/At { get; set; }")),
        ["an embedded abstract class"] = new(Shape, ["is not a concrete class with a parameterless constructor"], """
            public abstract class Place
            {
                public string City { get; set; } = "";
            }

            """ + Customer("[Embedded(\"home\")] public Place /*@*/Home { get; set; } = null!;")),
        ["an embedded class without a usable constructor"] = new(Shape, ["is not a concrete class with a parameterless constructor"], """
            public class Place
            {
                private Place() { }

                public string City { get; set; } = "";

                public static Place Create() => new();
            }

            """ + Customer("[Embedded(\"home\")] public Place /*@*/Home { get; set; } = Place.Create();")),
        ["an embedded class with ambiguous constructors"] = new(Shape, ["has more than one constructor can be called without arguments"], """
            public class Place
            {
                public Place(int rank = 0) { }

                public Place(string name = "") { }

                public string City { get; set; } = "";
            }

            """ + Customer("[Embedded(\"home\")] public Place /*@*/Home { get; set; } = new(0);")),
        ["an embedded class whose constructor the entity cannot call"] = new(Shape, ["the parameterless constructor of 'Library.Place' is not accessible from this assembly"],
            Customer("[Embedded(\"home\")] public Library.Place /*@*/Home { get; set; } = Library.Place.Create();"), Library: """
            public class Place
            {
                protected internal Place() { }

                public string City { get; set; } = "";

                public static Place Create() => new();
            }
            """),
        ["an embedded class with a required member the generated code does not set"] = new(Shape, ["its member 'Rank' is required"], """
            public class Ranked
            {
                public required int Rank;
            }

            public class Place : Ranked
            {
                public required string City { get; set; }
            }

            """ + Customer("[Embedded(\"home\")] public Place /*@*/Home { get; set; } = new() { City = \"\", Rank = 0 };")),
        ["an index on an embedded property"] = new("ORMLITE054", ["[Index] on embedded property 'Customer.Home' is not read"],
            Address + Customer("[Embedded(\"home\")] [Index] public Address /*@*/Home { get; set; } = new();")),
        ["a leaf that is no scalar"] = new(Shape, ["its leaf 'Lines' of type 'System.Collections.Generic.List<string>' is not a scalar column type"], """
            public class Place
            {
                public System.Collections.Generic.List<string> Lines { get; set; } = [];
            }

            """ + Customer("[Embedded(\"home\")] public Place /*@*/Home { get; set; } = new();")),
        ["a leaf with an ORM attribute a leaf does not take"] = new(Shape, ["its leaf 'City' carries [Key]"], """
            public class Place
            {
                [Key] public string City { get; set; } = "";

                [Column("zip_code")] public string Zip { get; set; } = "";

                [System.ComponentModel.Description("a leaf")] public string Street { get; set; } = "";
            }

            """ + Customer("[Embedded(\"home\")] public Place /*@*/Home { get; set; } = new();")),
        ["a leaf the generated code cannot set"] = new(Shape, ["its set accessor is private, so the generated code cannot assign it when it reads a row"], """
            public class Place
            {
                public string City { get; private set; } = "";
            }

            """ + Customer("[Embedded(\"home\")] public Place /*@*/Home { get; set; } = new();")),
        ["an index on a leaf"] = new("ORMLITE054", ["[Index] on 'Place.City' is not read: an embedded class has no table of its own"], """
            public class Place
            {
                [Index] public string /*@*/City { get; set; } = "";
            }

            """ + Customer("[Embedded(\"home\")] public Place Home { get; set; } = new();")),
        ["a leaf column that another property maps"] = new("ORMLITE051", ["Entity 'Customer' maps column 'home_city' more than once (Home.City, City)"], Address + """
            [Table("customers")]
            public class /*@*/Customer
            {
                public Guid Id { get; set; }

                [Embedded("home")] public Address Home { get; set; } = new();

                [Column("home_city")] public string City { get; set; } = "";
            }
            """),
    };

    public static TheoryData<string> Cases => [.. Rows.Keys];

    [SkippableTheory]
    [MemberData(nameof(Cases))]
    public void An_embedded_property_the_generator_refuses_fails_the_consumer_build(string shape)
    {
        Skip.IfNot(ConsumerBuild.Available, ConsumerBuild.PackagesVariable + " is not set");
        Rows[shape].AssertRefused();
    }
}
