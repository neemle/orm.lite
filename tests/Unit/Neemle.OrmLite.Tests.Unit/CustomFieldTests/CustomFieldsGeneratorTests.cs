using Microsoft.CodeAnalysis;
using Neemle.OrmLite.Generator;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Neemle.OrmLite.Tests.Unit.WriteModel;

namespace Neemle.OrmLite.Tests.Unit.CustomFieldTests;

/// <summary>
/// ORML-310 AC1 and AC3 on the generator (Unit tier, the generator runs in this process): a CustomFields property is one
/// hidden NOT NULL JSON column read through CustomFields.FromStorage and written as CustomFields.Document, a second one or
/// a misplaced one is refused with its own id, a single-table variant may not declare one, the capability of every provider
/// is checked, and the analyzer names an unsupported value type at a call.
/// </summary>
public sealed class CustomFieldsGeneratorTests
{
    private const string Plain = """
        [Table("docs")]
        public sealed class Doc
        {
            [Key] public Guid Id { get; set; }
            public CustomFields Fields { get; set; } = new();
        }
        """;

    private static string Tight(string text) => System.Text.RegularExpressions.Regex.Replace(text, @"\s+", "");

    private static string[] Ids(string source) => [.. Generate.Run(source).Diagnostics.Select(d => d.Id)];

    [Fact(DisplayName = "AC1 a CustomFields property is one NOT NULL JSON column: read through FromStorage, written as Document, its writer registered, and the output compiles")]
    public void The_property_is_one_json_column()
    {
        var result = Generate.Run(Plain);

        Assert.Empty(result.Diagnostics);
        Assert.Empty(result.CompileErrors);
        var text = Tight(result.Text);
        Assert.Contains(Tight(".Property(\"Fields\", \"fields\", Nodes.ColumnType.Json, false, false)"), text);
        Assert.Contains(Tight("e.Fields = global::Neemle.OrmLite.CustomFields.FromStorage(r.GetString(o1));"), text);
        Assert.Contains(Tight("global::Neemle.OrmLite.CustomFields.Document(e.Fields)"), text);
        Assert.Contains(Tight(".JsonColumn(\"Fields\", global::Neemle.OrmLite.CustomFields.Writer)"), text);
        Assert.DoesNotContain("JsonCodec", result.Text, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "AC1 the column is named by [Column] or by the naming convention, and an inherited property is mapped")]
    public void The_column_name_and_inheritance()
    {
        var result = Generate.Run("""
            public abstract class Base { public CustomFields Extra { get; set; } = new(); }
            [Table("named")]
            public sealed class Named : Base { [Key] public Guid Id { get; set; } }
            [Table("renamed")]
            public sealed class Renamed { [Key] public Guid Id { get; set; } [Column("custom")] public CustomFields Fields { get; set; } = new(); }
            """);

        Assert.Empty(result.Diagnostics);
        Assert.Empty(result.CompileErrors);
        var text = Tight(result.Text);
        Assert.Contains(Tight(".Property(\"Extra\", \"extra\", Nodes.ColumnType.Json, false, false)"), text);
        Assert.Contains(Tight(".Property(\"Fields\", \"custom\", Nodes.ColumnType.Json, false, false)"), text);
    }

    [Theory(DisplayName = "AC1 the column of a CustomFields property is NOT NULL with the empty object as its default, on both providers, in the baseline migration")]
    [InlineData("postgres")]
    [InlineData("sqlite")]
    public void The_baseline_creates_a_not_null_column_with_the_empty_object(string provider)
    {
        var descriptor = EntityDescriptor.Of("Doc", "docs", true)
            .Property("Id", "id", ColumnType.Uuid, false, true)
            .Property("Fields", "fields", ColumnType.Json, false, false)
            .JsonColumn("Fields", CustomFields.Writer);

        var baseline = OrmSchema.Of("t", descriptor).Baseline();
        var text = DdlCompiler.Render(baseline, provider == "postgres" ? PostgresProvider.Instance : SqliteProvider.Instance);

        var create = Assert.Single(text, t => t.Contains("CREATE TABLE", StringComparison.Ordinal));
        Assert.Contains("\"fields\"", create, StringComparison.Ordinal);
        Assert.Contains("NOT NULL", create, StringComparison.Ordinal);
        Assert.Contains("'{}'", create, StringComparison.Ordinal);
        if (provider == "postgres") Assert.Contains("jsonb", create, StringComparison.OrdinalIgnoreCase);
        else Assert.Contains("json_valid(\"fields\")", create, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "AC1 a second CustomFields property, declared or inherited, is ORMLITE057 naming every one, and a single one is accepted")]
    public void A_second_property_is_refused()
    {
        var twice = Generate.Run("""
            [Table("docs")]
            public sealed class Doc { [Key] public Guid Id { get; set; } public CustomFields A { get; set; } = new(); public CustomFields B { get; set; } = new(); }
            """);
        var inherited = Generate.Run("""
            public abstract class Base { public CustomFields A { get; set; } = new(); }
            [Table("docs")]
            public sealed class Doc : Base { [Key] public Guid Id { get; set; } public CustomFields B { get; set; } = new(); }
            """);

        foreach (var result in new[] { twice, inherited })
        {
            var refusal = Assert.Single(result.Diagnostics, d => d.Id == "ORMLITE057");
            Assert.Contains("A", refusal.GetMessage(), StringComparison.Ordinal);
            Assert.Contains("B", refusal.GetMessage(), StringComparison.Ordinal);
            Assert.Equal(DiagnosticSeverity.Error, refusal.Severity);
        }
        Assert.DoesNotContain("ORMLITE057", Ids(Plain));
    }

    public static TheoryData<string, string, string> Misplaced => new()
    {
        { "a view", "V.Fields", """
            [View("v")]
            public sealed class V { [Key] public Guid Id { get; set; } public CustomFields Fields { get; set; } = new(); }
            """ },
        { "[CalculatedLower]", "T.Fields", """
            [Table("t")]
            public sealed class T { [Key] public Guid Id { get; set; } public string Name { get; set; } = ""; [CalculatedLower("Name")] public CustomFields Fields { get; set; } = new(); }
            """ },
        { "[NotAColumn]", "T.Fields", """
            [Table("t")]
            public sealed class T { [Key] public Guid Id { get; set; } [NotAColumn] public CustomFields Fields { get; set; } = new(); }
            """ },
        { "[JsonColumn]", "T.Fields", """
            [Table("t")]
            public sealed class T { [Key] public Guid Id { get; set; } [JsonColumn] public CustomFields Fields { get; set; } = new(); }
            """ },
        { "[Embedded]", "T.Fields", """
            [Table("t")]
            public sealed class T { [Key] public Guid Id { get; set; } [Embedded("x")] public CustomFields Fields { get; set; } = new(); }
            """ },
        { "nullable", "T.Fields", """
            [Table("t")]
            public sealed class T { [Key] public Guid Id { get; set; } public CustomFields? Fields { get; set; } }
            """ },
        { "[Key]", "T.Fields", """
            [Table("t")]
            public sealed class T { [Key] public CustomFields Fields { get; set; } = new(); }
            """ },
        { "get-only", "T.Fields", """
            [Table("t")]
            public sealed class T { [Key] public Guid Id { get; set; } public CustomFields Fields { get; } = new(); }
            """ },
        { "not public", "T.Fields", """
            [Table("t")]
            public sealed class T { [Key] public Guid Id { get; set; } internal CustomFields Fields { get; set; } = new(); }
            """ },
    };

    [Theory(DisplayName = "AC1 a CustomFields property on a view, a calculated or [NotAColumn] property, with [JsonColumn] or [Embedded], nullable, a key, or one the mapping cannot reach is ORMLITE058 and no column")]
    [MemberData(nameof(Misplaced))]
    public void A_misplaced_property_is_refused(string why, string named, string source)
    {
        var result = Generate.Run(source);

        var refusal = Assert.Single(result.Diagnostics, d => d.Id == "ORMLITE058");
        Assert.Contains("'" + named + "'", refusal.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("CustomFields", refusal.GetMessage(), StringComparison.Ordinal);
        Assert.DoesNotContain(result.Diagnostics, d => d.Id != "ORMLITE058" && d.Severity == DiagnosticSeverity.Error);
        Assert.DoesNotContain("\"Fields\", \"fields\"", result.Text, StringComparison.Ordinal);
        Assert.Empty(result.CompileErrors);
        Assert.True(why.Length > 0);
    }

    [Fact(DisplayName = "AC1 a CustomFields leaf of an embedded class is no scalar column and is ORMLITE050")]
    public void An_embedded_leaf_is_refused()
    {
        var ids = Ids("""
            public sealed class Box { public CustomFields Inner { get; set; } = new(); }
            [Table("t")]
            public sealed class T { [Key] public Guid Id { get; set; } [Embedded("b")] public Box Box { get; set; } = new(); }
            """);

        Assert.Contains("ORMLITE050", ids);
    }

    [Fact(DisplayName = "AC1 a CustomFields property on a single-table root is accepted and every variant reads and writes it; on a variant it is ORMLITE055 saying to declare it on the root")]
    public void A_single_table_root_may_declare_it_and_a_variant_may_not()
    {
        var root = Generate.Run("""
            [SingleTable("boards", "kind")]
            public abstract class Board { [Key] public Guid Id { get; set; } public CustomFields Fields { get; set; } = new(); }
            [Variant("kanban")] public sealed class Kanban : Board { public int Lanes { get; set; } }
            [Variant("list")] public sealed class Checklist : Board { public int Items { get; set; } }
            """);
        var variant = Generate.Run("""
            [SingleTable("boards", "kind")]
            public abstract class Board { [Key] public Guid Id { get; set; } }
            [Variant("kanban")] public sealed class Kanban : Board { public CustomFields Fields { get; set; } = new(); }
            [Variant("list")] public sealed class Checklist : Board { public int Items { get; set; } }
            """);

        Assert.Empty(root.Diagnostics);
        Assert.Empty(root.CompileErrors);
        Assert.Contains(Tight(".Property(\"Fields\", \"fields\", Nodes.ColumnType.Json, false, false)"), Tight(root.Text));
        var refusal = Assert.Single(variant.Diagnostics, d => d.Id == "ORMLITE055");
        Assert.Contains("'Kanban'", refusal.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("CustomFields property 'Fields'", refusal.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("declare the CustomFields property on the root 'Board'", refusal.GetMessage(), StringComparison.Ordinal);
        Assert.DoesNotContain(variant.Diagnostics, d => d.Id is "ORMLITE057" or "ORMLITE058");
    }

    private sealed class Manifest(string provider, string text) : AdditionalText
    {
        public override string Path { get; } = "/assets/ormlite.capabilities." + provider + ".txt";

        public override Microsoft.CodeAnalysis.Text.SourceText GetText(CancellationToken cancellationToken = default) =>
            Microsoft.CodeAnalysis.Text.SourceText.From(text, System.Text.Encoding.UTF8);
    }

    [Fact(DisplayName = "AC1 a CustomFields property needs the JsonDocument capability of every provider the project targets (ORMLITE015)")]
    public void A_property_needs_json_documents()
    {
        var manifest = string.Join("\n", Enum.GetValues<Capability>().Select(c => c + "=" + (c == Capability.JsonDocument ? "None" : "Native")));
        var result = Generate.Run(Plain, BuildProperties.Of("OrmLiteProviders", "bare"), [new Manifest("bare", manifest)]);

        var needs = result.Diagnostics.Where(d => d.Id == "ORMLITE015").Select(d => d.GetMessage()).ToList();
        Assert.Contains(needs, m => m.Contains("the CustomFields property 'Fields'", StringComparison.Ordinal)
            && m.Contains("JsonDocument", StringComparison.Ordinal));
    }

    private static string Calls(string body) => """
        public sealed class Doc { public Guid Id { get; set; } public CustomFields Fields { get; set; } = new(); }
        public static class Use
        {
            public static void Run(CustomFields bag, Query<Doc> q, IReadOnlyList<string> list, System.Collections.Generic.List<string> concrete)
            {
        """ + body + """

            }
            public static void Generic<TValue>(CustomFields bag, Query<Doc> q, TValue value)
            {
                bag.Get<TValue>("a"); bag.TryGet<TValue>("a", out _); bag.Set("a", value); q.SetCustomField(d => d.Fields, "a", value);
            }
        }
        """;

    private static IReadOnlyList<Diagnostic> Unsupported(string body) =>
        [.. Generate.Analyze(new CustomFieldsAnalyzer(), "using System.Collections.Generic;\n" + Calls(body)).Where(d => d.Id == "ORMLITE059")];

    [Fact(DisplayName = "AC3 the eleven value types are accepted at Get, TryGet, Set and SetCustomField, and a type parameter gets no diagnostic")]
    public void The_eleven_types_are_accepted()
    {
        var body = string.Concat(new[]
        {
            "string", "bool", "int", "long", "decimal", "double", "Guid", "DateOnly", "DateTimeOffset", "IReadOnlyList<string>", "Neemle.JsonLite.JsonLiteValue",
        }.Select(t => $"bag.Get<{t}>(\"a\"); bag.TryGet<{t}>(\"a\", out _); bag.Set<{t}>(\"a\", default!); q.SetCustomField<{t}>(d => d.Fields, \"a\", default!);\n"))
            + "bag.Set(\"a\", 1); bag.Set(\"a\", list); q.SetCustomField(d => d.Fields, \"a\", \"x\"); q.RemoveCustomField(d => d.Fields, \"a\"); bag.Remove(\"a\"); bag.Contains(\"a\");";

        Assert.Empty(Unsupported(body));
    }

    [Theory(DisplayName = "AC3 a compile-time type outside the eleven at a call is ORMLITE059 naming the call and the type")]
    [InlineData("bag.Get<float>(\"a\");", "CustomFields.Get", "float")]
    [InlineData("bag.TryGet<short>(\"a\", out _);", "CustomFields.TryGet", "short")]
    [InlineData("bag.Set(\"a\", 1.5f);", "CustomFields.Set", "float")]
    [InlineData("bag.Get<int?>(\"a\");", "CustomFields.Get", "int?")]
    [InlineData("bag.Set<int?>(\"a\", 3);", "CustomFields.Set", "int?")]
    [InlineData("bag.Set(\"a\", concrete);", "CustomFields.Set", "System.Collections.Generic.List<string>")]
    [InlineData("bag.Get<string[]>(\"a\");", "CustomFields.Get", "string[]")]
    [InlineData("bag.Get<object>(\"a\");", "CustomFields.Get", "object")]
    [InlineData("q.SetCustomField(d => d.Fields, \"a\", 1.5f);", "Query.SetCustomField", "float")]
    [InlineData("q.SetCustomField(d => d.Fields, \"a\", concrete);", "Query.SetCustomField", "System.Collections.Generic.List<string>")]
    public void An_unsupported_type_is_named(string call, string method, string type)
    {
        var found = Assert.Single(Unsupported(call));

        Assert.Equal(DiagnosticSeverity.Error, found.Severity);
        Assert.Contains("'" + method + "'", found.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("'" + type + "'", found.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("IReadOnlyList<string>", found.GetMessage(), StringComparison.Ordinal);
    }
}
