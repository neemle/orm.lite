using Microsoft.CodeAnalysis;
using static Neemle.OrmLite.Tests.Unit.Gaps.GeneratorAccessToIdentifiers.ForeignKeyFixture;

namespace Neemle.OrmLite.Tests.Unit.Gaps.GeneratorAccessToIdentifiers;

// ORMLITE035 on a reference and an inverse declaration (ORML-341 slice 3).
public sealed class ForeignKeyReferenceTests
{
    private const string Extra = """
        [Table("extras")] public class Extra
        {
            public System.Guid Id { get; set; }
            public System.Guid OtherId { get; set; }
            [ForeignKey("fk_extras_other", ReferentialAction.Restrict)]
            public Parent Other { get; set; } = null!;
        }
        """;

    private const string Navigation = "public Parent Other { get; set; } = null!;";

    private const string Attribute = "ForeignKey(\"fk_extras_other\", ReferentialAction.Restrict)";

    private static readonly string[] Keys = [Key("ExtraOrm", "fk_extras_other", "other_id", "parents", "Restrict")];

    [Theory(DisplayName = "a table name that is taken or not a name refuses the schema")]
    [InlineData("PARENTS", "PARENTS")]
    [InlineData("", "<invalid>")]
    public void A_table_name_must_be_a_name_of_its_own(string table, string shown) => OneChange(
        Extra, Keys, "[Table(\"extras\")]", "[Table(\"" + table + "\")]",
        source => [Invalid(Slice.At(source, "class ", "Extra"), shown, "<schema>", "InvalidName or ConflictingDeclaration")]);

    [Fact(DisplayName = "a blank column name refuses the schema")]
    public void A_column_must_be_a_name() => OneChange(
        Extra, Keys, "public System.Guid OtherId", "[Column(\" \")] public System.Guid OtherId",
        source => [Invalid(Slice.At(source, "class ", "Extra"), "extras", "<schema>", "UnmappedColumn or InvalidName")]);

    [Fact(DisplayName = "two columns that differ in case only refuse the schema")]
    public void A_column_is_taken_once() => OneChange(
        Extra, Keys, "public System.Guid OtherId { get; set; }",
        "public System.Guid OtherId { get; set; } [Column(\"OTHER_ID\")] public int Copy { get; set; }",
        source =>
        [
            Shared(Slice.At(source, "System.Guid ", "OtherId"), "OtherId", "other_id", "Copy"),
            Shared(Slice.At(source, "int ", "Copy"), "Copy", "OTHER_ID", "OtherId"),
            Invalid(Slice.At(source, "class ", "Extra"), "extras", "<schema>", "UnmappedColumn or InvalidName"),
        ]);

    [Fact(DisplayName = "a managed table with two unordered keys is an unsupported key, on the table and on its reference")]
    public void Two_keys_are_unsupported() => OneChange(
        Extra, Keys, "public System.Guid Id { get; set; }",
        "[Key] public System.Guid Id { get; set; } [Key] public int Second { get; set; }",
        source =>
        [
            Slice.Error(Slice.At(source, "class ", "Extra"), "ORMLITE022", TwoKeys("Extra", "Id, Second")),
            Invalid(Slice.At(source, "class ", "Extra"), "extras", "<schema>", "UnsupportedKey"),
            Invalid(Slice.At(source, "[", Attribute), "extras", "Other", "UnsupportedKey"),
        ]);

    [Theory(DisplayName = "a blank constraint name, an unknown action and a taken name are refused on the declaration")]
    [InlineData("\" \"", "ReferentialAction.Restrict", "InvalidName")]
    [InlineData("\"fk_extras_other\"", "(ReferentialAction)4", "InvalidDeleteAction")]
    [InlineData("\"fk_extras_other\"", "(ReferentialAction)(-1)", "InvalidDeleteAction")]
    [InlineData("\"fk_extras_other\"", "ReferentialAction.SetNull", "NonNullableSetNull")]
    [InlineData("\"FK_CHILDREN_PARENT\"", "ReferentialAction.Restrict", "DuplicateName")]
    public void The_declaration_itself_is_checked(string name, string action, string reason)
    {
        var attribute = "ForeignKey(" + name + ", " + action + ")";

        OneChange(
            Extra, Keys, Attribute, attribute,
            source => [Invalid(Slice.At(source, "[", attribute), "extras", "Other", reason)]);
    }

    [Fact(DisplayName = "a foreign key of another type than the key is incompatible")]
    public void The_column_has_the_type_of_the_key() => OneChange(
        Extra, Keys, "public System.Guid OtherId", "public int OtherId",
        source =>
        [
            Invalid(Slice.At(source, "[", Attribute), "extras", "Other", "IncompatibleKey"),
            NotLoadable(
                Slice.At(source, "class ", "Extra"), "Extra", "Other",
                "its foreign key 'OtherId' is int but the key 'Id' of 'Parent' is System.Guid"),
        ]);

    [Fact(DisplayName = "a reference whose foreign key is no property has no column")]
    public void The_column_is_a_property() => OneChange(
        Extra, Keys, Navigation, "[Reference(\"Missing\")] " + Navigation,
        source =>
        [
            Invalid(Slice.At(source, "[", Attribute), "extras", "Other", "UnmappedColumn"),
            NotLoadable(
                Slice.At(source, "class ", "Extra"), "Extra", "Other",
                "its foreign key 'Missing' is not a mapped property of 'Extra'. Add that property, name the key "
                + "property with [Reference(\"...\")] on the navigation, or mark the navigation [NotAColumn]"),
        ]);

    [Fact(DisplayName = "a declaration on a plain column is no relation")]
    public void A_column_is_no_relation() => OneChange(
        Extra, Keys, Navigation, "public string Other { get; set; } = \"\";",
        source => [Invalid(Slice.At(source, "[", Attribute), "extras", "Other", "UnknownRelation")]);

    [Fact(DisplayName = "a target in a referenced assembly has no place in this baseline")]
    public void A_referenced_target_is_an_external_baseline() => OneChange(
        Extra, Keys, Navigation, "public Library.Remote Other { get; set; } = null!;",
        source => [Invalid(Slice.At(source, "[", Attribute), "extras", "Other", "ExternalBaseline")],
        Library());

    [Fact(DisplayName = "a target this build does not manage is an unmanaged endpoint")]
    public void The_target_is_managed() => OneChange(
        Extra, Keys, Navigation,
        "public Loose Other { get; set; } = null!; } [Table(\"loose\", Managed = false)] public class Loose "
        + "{ public System.Guid Id { get; set; }",
        source => [Invalid(Slice.At(source, "[", Attribute), "extras", "Other", "UnmanagedEndpoint")]);

    [Fact(DisplayName = "a view is an unmanaged endpoint and has no get by key")]
    public void The_target_is_no_view() => OneChange(
        Extra, Keys, Navigation,
        "[Reference(\"OtherId\")] public Glance Other { get; set; } = null!; } [View(\"glances\")] public class Glance "
        + "{ public System.Guid Id { get; set; }",
        source =>
        [
            Invalid(Slice.At(source, "[", Attribute), "extras", "Other", "UnmanagedEndpoint"),
            NotLoadable(
                Slice.At(source, "class ", "Extra"), "Extra", "Other",
                "'Glance' is a view, which has no get by key to load it with"),
        ]);

    [Fact(DisplayName = "an owner this build does not manage is an unmanaged endpoint")]
    public void The_owner_is_managed() => OneChange(
        Extra, Keys, "[Table(\"extras\")]", "[Table(\"extras\", Managed = false)]",
        source => [Invalid(Slice.At(source, "[", Attribute), "extras", "Other", "UnmanagedEndpoint")]);

    [Fact(DisplayName = "a target the generated code cannot name is no relation")]
    public void The_target_is_generated() => OneChange(
        Extra, Keys, Navigation,
        "public Crate<int> Other { get; set; } = null!; } [Table(\"crates\")] public class Crate<T> "
        + "{ public System.Guid Id { get; set; }",
        source =>
        [
            Unnameable(Slice.At(source, "class ", "Crate"), "Crate"),
            Invalid(Slice.At(source, "[", Attribute), "extras", "Other", "UnknownRelation"),
        ]);

    [Fact(DisplayName = "an owner the generated code cannot name declares no relation")]
    public void The_owner_is_generated() => OneChange(
        Extra, Keys, "public class Extra", "public class Extra<T>",
        source =>
        [
            Unnameable(Slice.At(source, "class ", "Extra"), "Extra"),
            Invalid(Slice.At(source, "[", Attribute), "extras", "Other", "UnknownRelation"),
        ]);

    [Fact(DisplayName = "a target without a key is an unsupported key")]
    public void The_target_has_a_key() => OneChange(
        Extra, Keys, Navigation,
        "public Bare Other { get; set; } = null!; } [Table(\"bare\")] public class Bare "
        + "{ public System.Guid Code { get; set; }",
        source =>
        [
            Invalid(Slice.At(source, "[", Attribute), "extras", "Other", "UnsupportedKey"),
            NotLoadable(
                Slice.At(source, "class ", "Extra"), "Extra", "Other",
                "'Bare' has no key property, so there is no get by key to load it with"),
        ]);

    [Fact(DisplayName = "a nullable target key is an unsupported key")]
    public void The_target_key_is_required() => OneChange(
        Extra, Keys, Navigation,
        "public Maybe Other { get; set; } = null!; } [Table(\"maybe\")] public class Maybe "
        + "{ [Key] public System.Guid? Code { get; set; }",
        source => [Invalid(Slice.At(source, "[", Attribute), "extras", "Other", "UnsupportedKey")]);

    [Fact(DisplayName = "a target that lost one of its keys is an unsupported key")]
    public void The_target_kept_its_keys() => OneChange(
        Extra, Keys, Navigation,
        "public Lost Other { get; set; } = null!; } [Table(\"lost\")] public class Lost "
        + "{ public System.Guid Id { get; set; } [Key] public System.Guid Second { get; private set; }",
        source =>
        [
            Slice.Error(
                Slice.At(source, "System.Guid ", "Second"), "ORMLITE023",
                "Property 'Lost.Second' cannot be handled by the generated code: its set accessor is private, so the "
                + "generated code cannot assign it when it reads a row; the property is not mapped and no loader that "
                + "reads it is generated. Make the accessor public, internal or init, or mark the property "
                + "[NotAColumn]"),
            Invalid(Slice.At(source, "[", Attribute), "extras", "Other", "UnsupportedKey"),
        ]);

    [Fact(DisplayName = "an inverse declaration with an unmanaged child is refused as an unmanaged endpoint")]
    public void The_inverse_child_is_managed()
    {
        const string extra = """
            [Table("owners")] public class Owner
            {
                public System.Guid Id { get; set; }
                [ForeignKey("fk_owned_owner", ReferentialAction.Cascade)]
                public System.Collections.Generic.List<Owned> Items { get; set; } = new();
            }
            [Table("owned")] public class Owned { public System.Guid Id { get; set; } public System.Guid OwnerId { get; set; } }
            """;

        // A second ORMLITE035, UnknownRelation, comes from a defect of the generator: it is neither required nor refused.
        OneChangeBeside(
            extra, [Key("OwnedOrm", "fk_owned_owner", "owner_id", "owners", "Cascade")],
            "[Table(\"owned\")]", "[Table(\"owned\", Managed = false)]",
            source => Invalid(Declaration(source), "owners", "Items", "UnknownRelation"),
            source => [Invalid(Declaration(source), "owners", "Items", "UnmanagedEndpoint")]);

        static string Declaration(string source) =>
            Slice.At(source, "[", "ForeignKey(\"fk_owned_owner\", ReferentialAction.Cascade)");
    }

    [Fact(DisplayName = "one column may point at two tables: both keys are built, in the order of their names")]
    public void One_column_may_reference_two_tables()
    {
        // Declared against the order of their names.
        const string extra = """
            [Table("others")] public class Second { public System.Guid Id { get; set; } }
            [Table("extras")] public class Extra
            {
                public System.Guid Id { get; set; }
                public System.Guid SharedId { get; set; }
                [Reference("SharedId")] [ForeignKey("fk_z_parent", ReferentialAction.Cascade)]
                public Parent First { get; set; } = null!;
                [Reference("SharedId")] [ForeignKey("fk_a_second", ReferentialAction.Restrict)]
                public Second Other { get; set; } = null!;
            }
            """;
        string[] keys =
        [
            Key("ExtraOrm", "fk_a_second", "shared_id", "others", "Restrict"),
            Key("ExtraOrm", "fk_z_parent", "shared_id", "parents", "Cascade"),
        ];

        Succeeds(extra, keys);

        Slice.InOrder(
            keys,
            Slice.Generate(Base + extra).Calls("ForeignKey")
                .Where(call => call.StartsWith("ExtraOrm: ", StringComparison.Ordinal)));
    }

    [Fact(DisplayName = "variants, a composite key and an unmanaged table with two keys leave the schema whole")]
    public void Tables_the_checks_pass_over()
    {
        const string source = Base + """
            [SingleTable("pets", "kind")] public abstract class Pet { public System.Guid Id { get; set; } }
            [Variant("cat")] public sealed class Cat : Pet { public string? Whisker { get; set; } }
            [Table("pairs")] public class Pair
            {
                [Key(Order = 1)] public System.Guid Left { get; set; }
                [Key(Order = 2)] public System.Guid Right { get; set; }
            }
            [Table("legacy", Managed = false)] public class Legacy
            {
                [Key] public System.Guid First { get; set; }
                [Key] public System.Guid Second { get; set; }
            }
            """;

        var run = Slice.Generate(source);

        Slice.Same(
            [Slice.Error(Slice.At(source, "class ", "Legacy"), "ORMLITE022", TwoKeys("Legacy", "First, Second"))],
            run.Diagnostics);
        Slice.Same([Retained], run.Calls("ForeignKey", "LinkForeignKey"));
        Assert.True(run.Declares("FixtureSchema"));
    }

    [Fact(DisplayName = "without a single declaration no foreign key check runs at all")]
    public void No_declaration_no_check()
    {
        var run = Slice.Generate(Slice.Usings + """
            [Table("parents")] public class Parent { public System.Guid Id { get; set; } }
            [Table("")] public class Unnamed { public System.Guid Id { get; set; } }
            """);

        Slice.Same([], run.Diagnostics);
        Assert.True(run.Declares("FixtureSchema"));
    }

    private static MetadataReference Library()
    {
        var compilation = Slice.Compilation(
            "using Neemle.OrmLite;\nnamespace Library;\n"
            + "[Table(\"remotes\")] public class Remote { public System.Guid Id { get; set; } }",
            assembly: "Library");
        Microsoft.CodeAnalysis.CSharp.CSharpGeneratorDriver
            .Create([new Neemle.OrmLite.Generator.OrmGenerator().AsSourceGenerator()], [],
                optionsProvider: Slice.Options(null))
            .RunGeneratorsAndUpdateCompilation(compilation, out var output, out _);
        using var image = new MemoryStream();
        var emitted = output.Emit(image);
        Assert.True(emitted.Success, string.Join("\n", emitted.Diagnostics));
        return MetadataReference.CreateFromImage(image.ToArray());
    }

    private static string Shared(string at, string property, string column, string other) => Slice.Error(
        at, "ORMLITE023",
        "Property 'Extra." + property + "' cannot be handled by the generated code: its column '" + column
        + "' is also the column of '" + other + "' (names are compared ignoring case). The generated code keeps one "
        + "property for each column: the descriptor of a table or a view would list the column twice, and a table then "
        + "fails when the assembly loads. Give it its own column with [Column], or mark one of them [NotAColumn]");

    private static string Unnameable(string at, string type) => Slice.Error(
        at, "ORMLITE025",
        "Entity '" + type + "' cannot be named by the generated code: it is a generic type, or nested in one, and the "
        + "generated code cannot supply type arguments, so a generic entity is not supported and it is not generated. "
        + "Declare a closed class");

    private static string TwoKeys(string type, string keys) =>
        "'" + type + "' declares 2 key properties (" + keys + "). Orm.Lite supports one key per entity: a get, update "
        + "or delete by key on several keys would act on every row that shares the first, so none is generated for '"
        + type + "'. Keep one [Key] (a property named Id is a key even without [Key]: remove the other [Key], or rename "
        + "the Id property and keep its column with [Column]), declare no key to insert and query only, address rows by "
        + "their columns through Query().Where(...), or make the keys one composite key by numbering every part with "
        + "[Key(Order = n)] from 1.";
}
