namespace Neemle.OrmLite.Tests.Integration.ConsumerBuild;

// ORML-310: each refusal of a CustomFields property and of its value types as a package consumer meets it, in a real
// `dotnet build` of the packed library: a second property (ORMLITE057), a misplaced one (ORMLITE058), one on a single-table
// variant (ORMLITE055) and a value type outside the eleven at a call (ORMLITE059, the packed analyzer). Each build fails with
// the error at the fixture's own token and writes no assembly. The Unit tier asserts the same as Diagnostic objects.
public sealed class CustomFieldRefusalBuildTests
{
    internal static readonly Dictionary<string, ConsumerBuild.Refusal> Rows = new()
    {
        ["a second CustomFields property"] = new("ORMLITE057", ["declares more than one CustomFields property (Fields, Extra)"], """
            [Table("docs")]
            public class /*@*/Doc
            {
                [Key] public Guid Id { get; set; }

                public CustomFields Fields { get; set; } = new();

                public CustomFields Extra { get; set; } = new();
            }
            """),
        ["a nullable CustomFields property"] = new("ORMLITE058", ["it is declared nullable"], """
            [Table("docs")]
            public class Doc
            {
                [Key] public Guid Id { get; set; }

                public CustomFields? /*@*/Fields { get; set; }
            }
            """),
        ["a CustomFields property that is also a JSON column"] = new("ORMLITE058", ["it is also [JsonColumn]"], """
            [Table("docs")]
            public class Doc
            {
                [Key] public Guid Id { get; set; }

                [JsonColumn] public CustomFields /*@*/Fields { get; set; } = new();
            }
            """),
        ["a CustomFields property of a view"] = new("ORMLITE058", ["a view has no table to hold it"], """
            [View("doc_views")]
            public class DocView
            {
                [Key] public Guid Id { get; set; }

                public CustomFields /*@*/Fields { get; set; } = new();
            }
            """),
        ["a CustomFields property of a single-table variant"] = new("ORMLITE055", ["declares the CustomFields property 'Fields' of its own"], """
            [SingleTable("boards", "kind")]
            public abstract class Board
            {
                [Key] public Guid Id { get; set; }
            }

            [Variant("kanban")]
            public sealed class /*@*/Kanban : Board
            {
                public CustomFields Fields { get; set; } = new();
            }
            """),
        ["a value type outside the eleven at Get"] = new("ORMLITE059", ["is called with the type 'float'"], """
            public static class Use
            {
                public static float Read(CustomFields bag) => /*@*/bag.Get<float>("a");
            }
            """),
        ["a list type other than IReadOnlyList of string at Set"] = new("ORMLITE059", ["is called with the type 'System.Collections.Generic.List<string>'"], """
            public static class Use
            {
                public static void Write(CustomFields bag, List<string> tags) => /*@*/bag.Set("tags", tags);
            }
            """),
    };

    public static TheoryData<string> Cases => [.. Rows.Keys];

    [SkippableTheory]
    [MemberData(nameof(Cases))]
    public void A_custom_field_declaration_or_call_the_generator_refuses_fails_the_consumer_build(string shape)
    {
        Skip.IfNot(ConsumerBuild.Available, ConsumerBuild.PackagesVariable + " is not set");

        Rows[shape].AssertRefused();
    }

    [SkippableFact]
    public void A_table_entity_with_one_custom_fields_property_builds_and_the_bag_works()
    {
        Skip.IfNot(ConsumerBuild.Available, ConsumerBuild.PackagesVariable + " is not set");

        var result = ConsumerBuild.Build("""
            [Table("docs")]
            public class Doc
            {
                [Key] public Guid Id { get; set; }

                public CustomFields Fields { get; set; } = new();
            }

            public static class Use
            {
                public static int Read(Doc doc)
                {
                    doc.Fields.Set("count", 3).Set<IReadOnlyList<string>>("tags", ["a"]);
                    return doc.Fields.Get<int>("count");
                }
            }
            """);

        Assert.True(result.ExitCode == 0, "the consumer build failed:\n" + result.Output);
        Assert.Contains("CustomFields", result.ReadGeneratedSources(), StringComparison.Ordinal);
    }
}
