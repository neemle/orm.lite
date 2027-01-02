using Neemle.OrmLite.Generator;

namespace Neemle.OrmLite.Tests.Unit.Gaps.GeneratorAccessToIdentifiers;

// THROWAWAY PROBE (ORML-341 slice 3), never merged. Each test states the behaviour a correct generator would have.
public sealed class ProbeTests
{
    private const string Goods = Slice.Usings + """
        [Table("goods")] public class Goods { public System.Guid Id { get; set; } public Jsonb Raw { get; set; } }
        public static class Use { public static void Run(MigrationBuilder b) { b.CreateSequence("s"); } }
        """;

    [Fact]
    public async Task P1_analyzer_survives_a_file_named_prefix_dot_txt()
    {
        var found = await Slice.Analyze(
            new CapabilityAnalyzer(), Slice.Compilation(Goods),
            [Slice.Text("ormlite.capabilities.txt", ""), Slice.Manifest("review", Capability.Sequence)],
            [("OrmLiteProviders", "review")]);

        Slice.Same(["ORMLITE016"], found.Select(f => f.Split(" | ")[1]));
    }

    [Fact]
    public void P1_generator_survives_a_file_named_prefix_dot_txt()
    {
        var run = Slice.Generate(
            Slice.Compilation(Goods),
            [Slice.Text("ormlite.capabilities.txt", ""), Slice.Manifest("review", Capability.JsonDocument)],
            [("OrmLiteProviders", "review")]);

        Slice.Same(["ORMLITE015"], run.Diagnostics.Select(f => f.Split(" | ")[1]));
        Assert.True(run.Declares("GoodsOrm"));
    }

    [Fact]
    public async Task P1_analyzer_survives_it_with_no_provider()
    {
        var found = await Slice.Analyze(
            new CapabilityAnalyzer(), Slice.Compilation(Goods), [Slice.Text("ormlite.capabilities.txt", "")]);

        Slice.Same([], found);
    }

    [Fact]
    public void P1_generator_survives_it_with_no_provider()
    {
        var run = Slice.Generate(Slice.Compilation(Goods), [Slice.Text("ormlite.capabilities.txt", "")]);

        Slice.Same([], run.Diagnostics);
        Assert.True(run.Declares("GoodsOrm"));
    }

    [Fact]
    public void P1_boundary_two_dots_is_no_crash()
    {
        var run = Slice.Generate(Slice.Compilation(Goods), [Slice.Text("ormlite.capabilities..txt", "")]);

        Slice.Same([], run.Diagnostics);
        Assert.True(run.Declares("GoodsOrm"));
    }

    [Theory]
    [InlineData("Db.CustomField<int>(name: \"1a\", fields: d.Fields)")]
    [InlineData("Db.CustomFieldHas(name: \"1a\", fields: d.Fields)")]
    public async Task P2_a_reordered_named_name_is_still_checked(string call)
    {
        var source = Slice.Usings + "public class Doc { public CustomFields Fields { get; set; } = new(); }\n"
            + "public static class Use { public static void Run(Doc d) { _ = " + call + "; } }";

        var found = await Slice.Analyze(new CustomFieldsAnalyzer(), Slice.Compilation(source));

        Slice.Same(["ORMLITE060"], found.Select(f => f.Split(" | ")[1]));
    }

    [Theory]
    [InlineData("bag.Get<float>()")]
    [InlineData("q.SetCustomField<float>()")]
    public async Task P3_a_consumers_lookalike_is_not_the_library(string call)
    {
        var source = "namespace Neemle.OrmLite {\n"
            + "public class CustomFields { public T Get<T>() => default!; }\n"
            + "public class Query<T> { public void SetCustomField<TValue>() { } }\n}\n"
            + "public static class Use { public static void Run(Neemle.OrmLite.CustomFields bag, "
            + "Neemle.OrmLite.Query<int> q) { " + call + "; } }";

        var found = await Slice.Analyze(
            new CustomFieldsAnalyzer(), Slice.Compilation(source, Slice.WithoutTheLibrary));

        Slice.Same([], found);
    }

    [Fact]
    public void P4_a_plain_platform_soft_delete_entity_gets_the_save_binding_the_runtime_accepts()
    {
        var run = Slice.Generate(Slice.Usings + """
            [Table("plain_rows")] public class Plain { public System.Guid Id { get; set; } }
            [Table("kept_rows")] [SoftDelete(Tenant = SoftDeleteAttribute.Platform)]
            public class Kept { public System.Guid Id { get; set; } public System.DateTime? DeletedAt { get; set; } }
            """);

        Slice.Same([], run.Diagnostics);
        Slice.Same(["PlainOrm", "KeptOrm"], run.ClassesWith("RegisterSave"));
    }

    [Fact]
    public void P6_an_inverse_declaration_is_not_refused_for_a_child_navigation_of_the_same_name()
    {
        var run = Slice.Generate(Slice.Usings + """
            [Table("others")] public class Stranger { public System.Guid Id { get; set; } }
            [Table("parents")] public class Parent
            {
                public System.Guid Id { get; set; }
                [ForeignKey("fk_child_parent", ReferentialAction.Cascade)]
                public System.Collections.Generic.List<Child> Items { get; set; } = new();
            }
            [Table("children")] public class Child
            {
                public System.Guid Id { get; set; }
                public System.Guid ParentId { get; set; }
                public Stranger? Items { get; set; }
            }
            """);

        Slice.Same(["ORMLITE026"], run.Diagnostics.Select(f => f.Split(" | ")[1]));
    }

    [Fact]
    public void P5_a_reference_to_a_class_that_is_no_entity_does_not_break_the_build()
    {
        var run = Slice.Generate(Slice.Usings + """
            public class Loose { public System.Guid Id { get; set; } }
            [Table("extras")] public class Extra
            {
                public System.Guid Id { get; set; }
                public System.Guid OtherId { get; set; }
                [Reference("OtherId")] public Loose Other { get; set; } = null!;
            }
            """);

        Assert.True(run.Declares("ExtraOrm"));
    }

    [Fact]
    public void P7_an_inverse_declaration_with_an_unmanaged_child_is_refused_once()
    {
        var run = Slice.Generate(Slice.Usings + """
            [Table("owners")] public class Owner
            {
                public System.Guid Id { get; set; }
                [ForeignKey("fk_owned_owner", ReferentialAction.Cascade)]
                public System.Collections.Generic.List<Owned> Items { get; set; } = new();
            }
            [Table("owned", Managed = false)] public class Owned
            {
                public System.Guid Id { get; set; }
                public System.Guid OwnerId { get; set; }
            }
            """);

        Slice.InOrder(
            ["Foreign key on 'owners.Items': UnmanagedEndpoint. The generated schema baseline is withheld."],
            run.Diagnostics.Select(f => f.Split(" | ")[3]));
    }

    [Fact]
    public void P8_a_link_to_a_target_with_no_key_is_refused()
    {
        var run = Slice.Generate(Slice.Usings + """
            [Table("posts")] public class Post
            {
                public System.Guid Id { get; set; }
                [ManyToMany("post_tags", "post_id", "tag_id")]
                public System.Collections.Generic.List<TagItem> Tags { get; set; } = new();
            }
            [Table("tags")] public class TagItem { public System.Guid Code { get; set; } }
            """);

        Slice.InOrder(["ORMLITE026"], run.Diagnostics.Select(f => f.Split(" | ")[1]));
        Slice.InOrder([], run.Calls("Link"));
    }
}
