using System.Diagnostics.CodeAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using Neemle.OrmLite.Generator;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// ORML-403 (design D7 and D8, owner decision A2/A3 fix now): ORMLITE016 names MaterializedView for the view members
// when a definition they are called with is materialized in a form the build can read, and DropView and DropViews no
// longer need ObjectMarker. The build reads two shapes and nothing else, and only at the call:
//   (a) an object creation of the library's ViewDefinition whose initializer assigns Materialized a constant true
//       (a literal, a const field, a cast around the creation), and
//   (b) Query<T>.AsView<TView> of a type declared [View(Materialized = true)];
// the params array of CreateViews and DropViews is read element by element. A definition held in a variable, a field
// or returned by a method, a with-expression, a non-constant Materialized and a collection-expression argument are
// NOT read: the run-time refusal is the backstop, and the rows below pin each of those limits.
public sealed class MaterializedViewArgumentTests
{
    private const string Definition = "new ViewDefinition(\"v\", null!)";

    private const string Materialized = "new ViewDefinition(\"v\", null!) { Materialized = true }";

    private const string Guard =
        "Take 'review' out of OrmLiteProviders, or guard the call for that provider and suppress ORMLITE016 around it.";

    // A consumer type set: a plain base entity and three view entities (materialized, plain, explicitly not).
    private const string Entities = """
        public sealed class Src { public int Id { get; set; } }
        [View("mv", Materialized = true)] public sealed class MatView { public int Id { get; set; } }
        [View("pv")] public sealed class PlainView { public int Id { get; set; } }
        [View("ov", Materialized = false)] public sealed class OffView { public int Id { get; set; } }
        """;

    private static string AsView(string view) =>
        "b.From<Src>().AsView<" + view + ">(c => c.Column(v => v.Id, s => s.Id))";

    [Theory(DisplayName = "a literal Materialized = true in the call names MaterializedView, once, for each of the "
        + "four members")]
    [InlineData("b.CreateView(" + Materialized + ");")]
    [InlineData("b.ReplaceView(" + Materialized + ");")]
    [InlineData("b.CreateViews(" + Materialized + ");")]
    [InlineData("b.DropViews(" + Materialized + ");")]
    public async Task A_literal_true_is_read(string statement)
    {
        var messages = await Messages(statement, "", "MaterializedView");

        Assert.Single(messages, m => m.Contains("MaterializedView", StringComparison.Ordinal));
    }

    [Theory(DisplayName = "a definition the build cannot read as materialized does not name MaterializedView: false, "
        + "absent, a non-constant value, a with-expression, a variable, a method result, a field")]
    [InlineData("b.CreateView(new ViewDefinition(\"v\", null!) { Materialized = false });", "")]
    [InlineData("b.CreateView(" + Definition + ");", "")]
    [InlineData(
        "var m = bool.Parse(\"true\"); b.CreateView(new ViewDefinition(\"v\", null!) { Materialized = m });", "")]
    [InlineData("b.CreateView(" + Definition + " with { Materialized = true });", "")]
    [InlineData("var d = " + Materialized + "; b.CreateView(d);", "")]
    [InlineData("ViewDefinition Make() => " + Materialized + "; b.CreateView(Make());", "")]
    [InlineData("b.CreateView(Held);", "private static readonly ViewDefinition Held = " + Materialized + ";")]
    [InlineData("b.CreateView(Flagged);", "private static bool Flag => true; "
        + "private static ViewDefinition Flagged => new ViewDefinition(\"v\", null!) { Materialized = Flag };")]
    public async Task What_the_build_cannot_read_is_left_to_the_runtime(string statement, string members)
    {
        Assert.Empty(await Messages(statement, members, "MaterializedView"));
    }

    [Theory(DisplayName = "a const field or a const local that is true counts, and so does a cast around the creation")]
    [InlineData(
        "b.CreateView(new ViewDefinition(\"v\", null!) { Materialized = Yes });", "private const bool Yes = true;")]
    [InlineData("const bool Yes = true; b.CreateView(new ViewDefinition(\"v\", null!) { Materialized = Yes });", "")]
    [InlineData("b.CreateView((ViewDefinition)" + Materialized + ");", "")]
    [InlineData("b.CreateView(new ViewDefinition(\"v\", null!) { Materialized = !false });", "")]
    public async Task A_constant_true_counts(string statement, string members)
    {
        Assert.Single(await Messages(statement, members, "MaterializedView"));
    }

    [Theory(DisplayName = "Query.AsView of a type declared [View(Materialized = true)] names MaterializedView, and "
        + "of a plain or an explicitly not materialized view type does not")]
    [InlineData("MatView", 1)]
    [InlineData("PlainView", 0)]
    [InlineData("OffView", 0)]
    public async Task AsView_is_read_by_the_view_type(string view, int expected)
    {
        var messages = await Messages("b.CreateView(" + AsView(view) + ");", Entities, "MaterializedView");

        Assert.Equal(expected, messages.Count);
    }

    [Theory(DisplayName = "CreateViews and DropViews read every element of the params array: one materialized "
        + "definition among several names the need once, written as arguments or as an array")]
    [InlineData("b.CreateViews(" + Definition + ", " + Materialized + ");")]
    [InlineData("b.CreateViews(new[] { " + Definition + ", " + Materialized + " });")]
    [InlineData("b.CreateViews(new ViewDefinition[] { " + Definition + ", " + Materialized + " });")]
    [InlineData("b.DropViews(" + Definition + ", " + Materialized + ");")]
    [InlineData("b.DropViews(new[] { " + Definition + ", " + Materialized + ", " + Materialized + " });")]
    public async Task A_materialized_element_of_an_array_is_read_once(string statement)
    {
        Assert.Single(await Messages(statement, "", "MaterializedView"));
    }

    [Fact(DisplayName = "a collection-expression argument is not read: the Roslyn the analyzer is built against has no "
        + "operation for it, and the run-time refusal remains")]
    public async Task A_collection_expression_is_a_stated_limit()
    {
        var messages = await Messages("b.CreateViews([" + Materialized + "]);", "", "MaterializedView");

        Assert.Empty(messages);
    }

    [Fact(DisplayName = "a method group reports the argument-independent needs of the member: ObjectMarker for "
        + "CreateView, nothing for DropViews and DropView")]
    public async Task A_method_group_has_no_arguments_to_read()
    {
        var create = await Messages("var f = b.CreateView;", "", "ObjectMarker", "MaterializedView");
        var drop = await Messages("var f = b.DropViews; var g = b.DropView;", "", "ObjectMarker", "MaterializedView");

        Assert.Single(create, m => m.Contains("ObjectMarker", StringComparison.Ordinal));
        Assert.Single(create);
        Assert.Empty(drop);
    }

    [Fact(DisplayName = "a materialized CreateView on a provider without ObjectMarker and MaterializedView reports "
        + "two messages, each ending with the guard remedy")]
    public async Task A_materialized_create_names_both_capabilities()
    {
        var messages = await Messages("b.CreateView(" + Materialized + ");", "", "ObjectMarker", "MaterializedView");

        Assert.Equal(2, messages.Count);
        Assert.Single(messages, m => m.Contains("ObjectMarker", StringComparison.Ordinal) && m.EndsWith(Guard));
        Assert.Single(messages, m => m.Contains("MaterializedView", StringComparison.Ordinal) && m.EndsWith(Guard));
    }

    [Fact(DisplayName = "DropView and a plain DropViews need no capability, while a plain CreateView still needs "
        + "ObjectMarker")]
    public async Task Drops_need_no_marker()
    {
        Assert.Empty(await Messages("b.DropView(\"v\");", "", "ObjectMarker", "MaterializedView"));
        Assert.Empty(await Messages("b.DropViews(" + Definition + ");", "", "ObjectMarker", "MaterializedView"));
        Assert.Empty(await Messages("b.DropViews();", "", "ObjectMarker", "MaterializedView"));
        var create = await Messages("b.CreateView(" + Definition + ");", "", "ObjectMarker", "MaterializedView");

        Assert.Single(create, m => m.Contains("ObjectMarker", StringComparison.Ordinal));
    }

    // Types that carry the library's simple names in another assembly and namespace: the build reads the library's.
    private const string Lookalikes = """
        //--top
        namespace Lookalike
        {
            public sealed record ViewDefinition(string View, Neemle.OrmLite.Nodes.Select Query)
            {
                public bool Materialized { get; init; }

                public static implicit operator Neemle.OrmLite.ViewDefinition(ViewDefinition f) => new(f.View, f.Query);
            }

            public sealed class Query<T>
            {
                public Neemle.OrmLite.ViewDefinition AsView<TView>() => new("v", null!);
            }

            [System.AttributeUsage(System.AttributeTargets.Class)]
            public sealed class ViewAttribute(string name) : System.Attribute
            {
                public bool Materialized { get; set; }
            }
        }
        """;

    [Fact(DisplayName = "a ViewDefinition of another assembly that converts to the library's is not read")]
    public async Task A_lookalike_definition_is_not_read()
    {
        Assert.Empty(await Messages(
            "b.CreateView(new Lookalike.ViewDefinition(\"v\", null!) { Materialized = true });", Lookalikes,
            "MaterializedView"));
    }

    [Fact(DisplayName = "an AsView of a Query that is not the library's is not read")]
    public async Task A_lookalike_query_is_not_read()
    {
        Assert.Empty(await Messages(
            "b.CreateView(new Lookalike.Query<Src>().AsView<MatView>());", Entities + Lookalikes, "MaterializedView"));
    }

    [Fact(DisplayName = "a view type that carries a [View] attribute of another assembly is not read")]
    public async Task A_lookalike_attribute_is_not_read()
    {
        const string Fake = "[Lookalike.View(\"fv\", Materialized = true)] "
            + "public sealed class FakeAttributed { public int Id { get; set; } }\n";

        Assert.Empty(await Messages(
            "b.CreateView(" + AsView("FakeAttributed") + ");", Entities + Fake + Lookalikes, "MaterializedView"));
    }

    [Theory(DisplayName = "a null, a missing or an empty argument adds nothing and raises no analyzer failure")]
    [InlineData("b.CreateView(null!);")]
    [InlineData("b.ReplaceView(null!);")]
    [InlineData("b.CreateViews();")]
    [InlineData("b.CreateViews(null!);")]
    [InlineData("b.DropViews();")]
    [InlineData("b.DropViews(null!);")]
    public async Task Odd_arguments_are_left_alone(string statement)
    {
        Assert.Empty(await Messages(statement, "", "MaterializedView"));
    }

    // An array creation without an initializer has no element list to read (Roslyn gives it a null Initializer).
    [Theory(DisplayName = "an array written without an initializer adds nothing and raises no analyzer failure")]
    [InlineData("b.CreateViews(new ViewDefinition[0]);")]
    [InlineData("b.CreateViews(new ViewDefinition[2]);")]
    [InlineData("b.DropViews(new ViewDefinition[0]);")]
    [InlineData("b.DropViews(new ViewDefinition[2]);")]
    public async Task An_array_without_an_initializer_is_left_alone(string statement)
    {
        Assert.Empty(await Messages(statement, "", "MaterializedView"));
    }

    private static async Task<List<string>> Messages(string statement, string members, params string[] none)
    {
        var parts = members.Split("//--top\n");
        var source = "using System;\nusing Neemle.OrmLite;\nusing Neemle.OrmLite.Nodes;\n"
            + "public static class Consumer {\n" + parts[0]
            + "\n  public static void Run(MigrationBuilder b) {\n    " + statement + "\n  }\n}\n"
            + (parts.Length > 1 ? parts[1] : "");
        var platform = ((string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Append(typeof(MigrationBuilder).Assembly.Location).Distinct(StringComparer.Ordinal)
            .Select(p => (MetadataReference)MetadataReference.CreateFromFile(p)).ToArray();
        var compilation = CSharpCompilation.Create(
            "MaterializedViewArgumentConsumer",
            [CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.Preview))],
            platform, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        Assert.Empty(compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));

        var options = new AnalyzerOptions([new Manifest(Levels(none))], new Configuration());
        var all = await compilation.WithAnalyzers([new CapabilityAnalyzer()], options).GetAnalyzerDiagnosticsAsync();

        Assert.DoesNotContain(all, d => d.Id == "AD0001");
        return all.Where(d => d.Id == "ORMLITE016").Select(d => d.GetMessage()).ToList();
    }

    // A capability the manifest does not list is read as None, so every capability is listed and only these are None.
    private static string Levels(string[] none) =>
        string.Concat(Enum.GetValues<Capability>().Select(
            c => c + "=" + (none.Contains(c.ToString()) ? "None" : "Native") + "\n"));

    private sealed class Manifest(string text) : AdditionalText
    {
        public override string Path => "ormlite.capabilities.review.txt";

        public override SourceText? GetText(CancellationToken cancellationToken = default) => SourceText.From(text);
    }

    private sealed class Configuration : AnalyzerConfigOptionsProvider
    {
        private readonly Bag _options = new();

        public override AnalyzerConfigOptions GlobalOptions => _options;

        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => _options;

        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => _options;
    }

    private sealed class Bag : AnalyzerConfigOptions
    {
        public override bool TryGetValue(string key, [NotNullWhen(true)] out string? value)
        {
            value = key == "build_property.OrmLiteProviders" ? "review" : null;
            return value is not null;
        }
    }
}
