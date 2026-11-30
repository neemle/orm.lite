namespace Neemle.OrmLite.Tests.Integration.ConsumerBuild;

// Each refusal of an [ExternalMapping] marker (ExternalMappingReader, ORMLITE053) as a package consumer meets it: a real
// `dotnet build` of the packed library fails with the error at the marker (or at each marker) and writes no assembly
// (TL ruling f6938f06, section 2b). A model from another assembly comes from a library project the consumer references.
public sealed class ExternalMappingRefusalBuildTests
{
    private const string Id = "ORMLITE053";

    private const string Contact = """
        public class Contact
        {
            public Guid Id { get; set; }

            public string Name { get; set; } = "";

            public string Email { get; set; } = "";
        }

        """;

    internal static readonly Dictionary<string, ConsumerBuild.Refusal> Rows = new()
    {
        ["a marker that names no model type"] = new(Id, ["[ExternalMapping] on 'ContactMap' names no model type"], """
            [ExternalMapping(typeof(int[]), "contacts")]
            public static partial class /*@*/ContactMap { }
            """),
        ["a marker without a table"] = new(Id, ["[ExternalMapping] on 'ContactMap' needs a table name and a column name"], Contact + """
            [ExternalMapping(typeof(Contact), null!)] [ExternalColumn(nameof(Contact.Id), "id", Key = true)]
            public static partial class /*@*/ContactMap { }
            """),
        ["a column without a name"] = new(Id, ["[ExternalMapping] on 'ContactMap' needs a table name and a column name"], Contact + """
            [ExternalMapping(typeof(Contact), "contacts")] [ExternalColumn(nameof(Contact.Id), "", Key = true)]
            public static partial class /*@*/ContactMap { }
            """),
        ["a marker that is not static"] = new(Id, ["'ContactMap' is not one"], Contact + """
            [ExternalMapping(typeof(Contact), "contacts")] [ExternalColumn(nameof(Contact.Id), "id", Key = true)]
            public partial class /*@*/ContactMap { }
            """),
        // A model without properties: the build reads the marker's model attributes before any member's, which is the
        // first use of that check in the compiler process.
        ["a marker that is not static, on a model without properties"] = new(Id, ["'TagMap' is not one"], """
            public class Tag
            {
            }

            [ExternalMapping(typeof(Tag), "tags")]
            public partial class /*@*/TagMap { }
            """),
        ["a nested marker"] = new(Id, ["'ContactMap' is not one"], Contact + """
            public static class Maps
            {
                [ExternalMapping(typeof(Contact), "contacts")] [ExternalColumn(nameof(Contact.Id), "id", Key = true)]
                public static partial class /*@*/ContactMap { }
            }
            """),
        ["a generic marker"] = new(Id, ["'ContactMap' is not one"], Contact + """
            [ExternalMapping(typeof(Contact), "contacts")] [ExternalColumn(nameof(Contact.Id), "id", Key = true)]
            public static partial class /*@*/ContactMap<T> { }
            """),
        ["a marker that is not partial"] = new(Id, ["'ContactMap' is not one"], Contact + """
            [ExternalMapping(typeof(Contact), "contacts")] [ExternalColumn(nameof(Contact.Id), "id", Key = true)]
            public static class /*@*/ContactMap { }
            """),
        ["a file-local marker"] = new(Id, ["'ContactMap' is not one"], Contact + """
            [ExternalMapping(typeof(Contact), "contacts")] [ExternalColumn(nameof(Contact.Id), "id", Key = true)]
            file static partial class /*@*/ContactMap { }
            """),
        ["a marker named like a generated member"] = new(Id, ["marker class 'Query' has the name of a member the generator declares on it"], Contact + """
            [ExternalMapping(typeof(Contact), "contacts")] [ExternalColumn(nameof(Contact.Id), "id", Key = true)]
            public static partial class /*@*/Query { }
            """),
        ["a model the assembly cannot reach"] = new(Id, ["'ContactMap' is not one", "is not accessible from this assembly"], """
            public static class People
            {
                private class Contact
                {
                    public Guid Id { get; set; }
                }

                [ExternalMapping(typeof(Contact), "contacts")] [ExternalColumn("Id", "id", Key = true)]
                public static partial class /*@*/ContactMap { }
            }
            """),
        ["a model with ambiguous constructors"] = new(Id, ["has more than one constructor can be called without arguments"], """
            public class Contact
            {
                public Contact(int rank = 0) { }

                public Contact(string name = "") { }

                public Guid Id { get; set; }
            }

            [ExternalMapping(typeof(Contact), "contacts")] [ExternalColumn(nameof(Contact.Id), "id", Key = true)]
            public static partial class /*@*/ContactMap { }
            """),
        ["a model whose parameterless constructor the mapping cannot call"] = new(Id, ["the parameterless constructor of 'Library.Contact' is not accessible from this assembly"], """
            [ExternalMapping(typeof(Library.Contact), "contacts")] [ExternalColumn(nameof(Library.Contact.Id), "id", Key = true)]
            public static partial class /*@*/ContactMap { }
            """, Library: """
            public class Contact
            {
                protected internal Contact() { }

                public Guid Id { get; set; }
            }
            """),
        ["two properties on one column"] = new(Id, ["'Contact' maps column 'name' more than once (Name, Email)"], Contact + """
            [ExternalMapping(typeof(Contact), "contacts")] [ExternalColumn(nameof(Contact.Id), "id", Key = true)]
            [ExternalColumn(nameof(Contact.Name), "name")] [ExternalColumn(nameof(Contact.Email), "NAME")]
            public static partial class /*@*/ContactMap { }
            """),
        ["a column without a property name"] = new(Id, ["[ExternalColumn(\"\")] names no public property of 'Contact'"], Contact + """
            [ExternalMapping(typeof(Contact), "contacts")] [ExternalColumn(nameof(Contact.Id), "id", Key = true)]
            [ExternalColumn(null!, "name")]
            public static partial class /*@*/ContactMap { }
            """),
        ["a column without a column name"] = new(Id, ["[ExternalMapping] on 'ContactMap' needs a table name and a column name"], Contact + """
            [ExternalMapping(typeof(Contact), "contacts")] [ExternalColumn(nameof(Contact.Id), "id", Key = true)]
            [ExternalColumn(nameof(Contact.Name), null!)]
            public static partial class /*@*/ContactMap { }
            """),
        ["a mapping with two keys"] = new("ORMLITE022", ["'Contact' declares 2 key properties"], Contact + """
            [ExternalMapping(typeof(Contact), "contacts")] [ExternalColumn(nameof(Contact.Id), "id", Key = true)]
            [ExternalColumn(nameof(Contact.Email), "email", Key = true)]
            public static partial class /*@*/ContactMap { }
            """),
        ["a column naming no property"] = new(Id, ["[ExternalColumn(\"Phone\")] names no public property of 'Contact'"], Contact + """
            [ExternalMapping(typeof(Contact), "contacts")] [ExternalColumn(nameof(Contact.Id), "id", Key = true)]
            [ExternalColumn("Phone", "phone")]
            public static partial class /*@*/ContactMap { }
            """),
        ["a column naming a property without a setter"] = new(Id, ["[ExternalColumn(\"Code\")] names no public property of 'Contact'"], """
            public class Contact
            {
                public Guid Id { get; set; }

                public string Code => "c";
            }

            [ExternalMapping(typeof(Contact), "contacts")] [ExternalColumn(nameof(Contact.Id), "id", Key = true)]
            [ExternalColumn(nameof(Contact.Code), "code")]
            public static partial class /*@*/ContactMap { }
            """),
        ["one property with two columns"] = new(Id, ["'Contact.Name' has more than one [ExternalColumn]"], Contact + """
            [ExternalMapping(typeof(Contact), "contacts")] [ExternalColumn(nameof(Contact.Id), "id", Key = true)]
            [ExternalColumn(nameof(Contact.Name), "name")] [ExternalColumn(nameof(Contact.Name), "full_name")]
            public static partial class /*@*/ContactMap { }
            """),
        ["a model property with an ORM attribute"] = new(Id, ["'Contact.Name' carries [Column], an ORM attribute"], """
            public class Contact
            {
                public Guid Id { get; set; }

                [Column("full_name")] public string Name { get; set; } = "";
            }

            [ExternalMapping(typeof(Contact), "contacts")] [ExternalColumn(nameof(Contact.Id), "id", Key = true)]
            public static partial class /*@*/ContactMap { }
            """),
        ["a model mapped twice"] = new(Id, ["is mapped by more than one [ExternalMapping]", "is mapped by more than one [ExternalMapping]"], Contact + """
            [ExternalMapping(typeof(Contact), "contacts")] [ExternalColumn(nameof(Contact.Id), "id", Key = true)]
            public static partial class /*@*/ContactMap { }

            [ExternalMapping(typeof(Contact), "people")] [ExternalColumn(nameof(Contact.Id), "id", Key = true)]
            public static partial class /*@*/PersonMap { }
            """),
        ["a model declared with ORM attributes"] = new(Id, ["is declared with ORM attributes at"], """
            [Table("contacts")]
            public class Contact
            {
                public Guid Id { get; set; }
            }

            [ExternalMapping(typeof(Contact), "contact_copies")] [ExternalColumn(nameof(Contact.Id), "id", Key = true)]
            public static partial class /*@*/ContactMap { }
            """),
    };

    public static TheoryData<string> Cases => [.. Rows.Keys];

    [SkippableTheory]
    [MemberData(nameof(Cases))]
    public void A_mapping_the_generator_refuses_fails_the_consumer_build(string shape)
    {
        Skip.IfNot(ConsumerBuild.Available, ConsumerBuild.PackagesVariable + " is not set");
        Rows[shape].AssertRefused();
    }
}
