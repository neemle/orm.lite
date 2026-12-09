using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using Neemle.OrmLite.Generator;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

public sealed class AddedNodeDiagnosticsTests
{
    private const string DropFunctionMessage =
        "'new DropFunction' needs the StoredFunction capability; provider 'review' does not support it. "
        + "Take 'review' out of OrmLiteProviders, or guard the call for that provider and suppress ORMLITE016 "
        + "around it.";

    private const string Usings = "using System;\nusing Neemle.OrmLite;\nusing Neemle.OrmLite.Nodes;\n";

    private const string NodeBody =
        "{ public override IReadOnlyList<Node> Children() => []; "
        + "public override void Accept(INodeVisitor visitor) { } }";

    [Theory(DisplayName = "a node created as the argument of MigrationBuilder.Add is one ORMLITE016 naming it")]
    [InlineData("b.Add(new DropFunction(\"f\"));")]
    [InlineData("b.Add((DropFunction)new(\"f\"));")]
    [InlineData("b.Add(op: new DropFunction(\"f\"));")]
    [InlineData("b.Add(new DropFunction(\"f\") { IfExists = false });")]
    [InlineData("b.Add((Node)new DropFunction(\"f\"));")]
    [InlineData("b.Add((Leaf)(DropFunction)new(\"f\"));")]
    [InlineData("b.Add(new DropFunction(\"f\") as Node);")]
    [InlineData("b.Add((new DropFunction(\"f\"))!);")]
    public async Task An_added_node_is_reported(string body) =>
        Assert.Equal(new[] { DropFunctionMessage }, await FamilyDiagnostics.CapabilityFindings(body, "StoredFunction"));

    [Theory(DisplayName = "a node with several needs is one ORMLITE016 for each of them, with the guard remedy")]
    [InlineData(
        "b.Add(new ConvertToLiveOnlyIndex(\"t\", NodeList.Empty, \"d\", \"a\", \"b\", true, \"v\", false));",
        "ConvertToLiveOnlyIndex", "AlterConstraint,ObjectMarker,PartialIndex")]
    [InlineData("b.Add(new ReconcileIndexes(NodeList.Empty));", "ReconcileIndexes", "CatalogGuard")]
    [InlineData(
        "b.Add(new RowHistoryInstall(\"app.actor\", NodeList.Empty));", "RowHistoryInstall",
        "ObjectMarker,RowHistoryTriggers")]
    public async Task Every_need_of_a_node_is_reported(string body, string node, string capabilities)
    {
        var found = await FamilyDiagnostics.CapabilityFindings(body, null);

        var expected = capabilities.Split(',').Select(capability =>
            "'new " + node + "' needs the " + capability + " capability; provider 'review' does not support it. "
            + "Take 'review' out of OrmLiteProviders, or guard the call for that provider and suppress ORMLITE016 "
            + "around it.");
        Assert.Equal(expected, found.Order(StringComparer.Ordinal));
    }

    [Theory(DisplayName = "a form in which Add does not take a node created there, or takes one with no fixed need, "
        + "is not reported")]
    [InlineData("b.Add(new DropTrigger(\"t\", \"g\"));")]
    [InlineData("var held = new DropFunction(\"f\"); b.Add(held);")]
    [InlineData("var held = new DropFunction(\"f\");")]
    [InlineData("b.Add(new Script(NodeList.Of(new Node[] { new DropFunction(\"f\") })));")]
    [InlineData("Func<Node, MigrationBuilder> add = b.Add; add(new DropFunction(\"f\"));")]
    [InlineData("b.Add(null!);")]
    [InlineData("b.Add(((object)new DropFunction(\"f\") as DropTrigger)!);")]
    [InlineData("b.Add((Node)(object)new DropFunction(\"f\"));")]
    [InlineData("b.Add((dynamic)new DropFunction(\"f\"));")]
    [InlineData("var one = b.Nodes.Count > 0; b.Add(one ? new DropFunction(\"f\") : new DropFunction(\"g\"));")]
    [InlineData("var one = b.Nodes.Count; b.Add(one switch { 0 => new DropFunction(\"f\"), _ => null! });")]
    [InlineData("Node? held = null; b.Add(held ?? new DropFunction(\"f\"));")]
    [InlineData("b.Add(new DropFunction(\"f\") with { IfExists = false });")]
    [InlineData("b.Add(new DropView(\"v\") { Materialized = true });")]
    [InlineData("b.Add(new HistoryRevertUpdate(null!, \"d\", NodeList.Empty, null));")]
    [InlineData("b.Add(new CreateIndex(\"i\", \"t\", NodeList.Empty, false, new Where(NodeList.Empty)));")]
    public async Task An_unread_form_is_not_reported(string body) =>
        Assert.Empty(await FamilyDiagnostics.CapabilityFindings(body, null));

    [Fact(DisplayName = "a member called inside the argument of Add is still checked")]
    public async Task A_member_inside_the_added_node_is_still_reported()
    {
        var found = await FamilyDiagnostics.CapabilityFindings(
            "b.Add(new CreateIndex(\"i\", \"t\", NodeList.Empty) "
            + "{ Method = IndexMethod.Inverted(InvertedOperatorClass.TrigramText) });",
            null);

        Assert.StartsWith(
            "'IndexMethod.Inverted' needs the InvertedIndex", Assert.Single(found), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a provider that supports the capability gives no ORMLITE016 for the added node")]
    public async Task A_supporting_provider_is_not_reported() =>
        Assert.Empty(await FamilyDiagnostics.CapabilityFindings("b.Add(new DropFunction(\"f\"));", "Sequence"));

    [Fact(DisplayName = "the builder member that adds the node itself stays one ORMLITE016")]
    public async Task A_builder_call_is_reported_once() =>
        Assert.StartsWith(
            "'MigrationBuilder.DropFunction' ",
            Assert.Single(await FamilyDiagnostics.CapabilityFindings("b.DropFunction(\"f\");", null)),
            StringComparison.Ordinal);

    [Theory(DisplayName = "the added node is reported at its creation")]
    [InlineData("b.Add(new DropFunction(\"f\"));", "new DropFunction(\"f\")")]
    [InlineData("b.Add((DropFunction)new(\"f\"));", "new(\"f\")")]
    public async Task The_report_stands_at_the_creation(string statement, string creation)
    {
        var found = Assert.Single(await Analyze(Consumer(statement), ["review"]));

        var span = found.Location.SourceSpan;
        Assert.Equal(creation, found.Location.SourceTree!.GetText().ToString(span));
    }

    [Fact(DisplayName = "each provider that refuses the capability is reported once")]
    public async Task Each_refusing_provider_is_reported()
    {
        var found = await Analyze(Consumer("b.Add(new DropFunction(\"f\"));"), ["first", "second"]);

        var messages = found.Select(d => d.GetMessage()).Order(StringComparer.Ordinal).ToList();
        Assert.Equal(2, messages.Count);
        Assert.Contains("provider 'first'", messages[0], StringComparison.Ordinal);
        Assert.Contains("provider 'second'", messages[1], StringComparison.Ordinal);
    }

    [Theory(DisplayName = "a type of the consumer that reuses a library name is not read as the library's")]
    [InlineData("namespace Fixture { public sealed record DropFunction(string F) : Node " + NodeBody + " }\n"
        + "namespace Fixture { public static class C { public static void Run(MigrationBuilder b) "
        + "{ b.Add(new DropFunction(\"f\")); } } }\n")]
    [InlineData("namespace Neemle.OrmLite.Nodes { public sealed record SetComment : Node " + NodeBody + " }\n"
        + "public static class C { public static void Run(MigrationBuilder b) "
        + "{ b.Add(new Neemle.OrmLite.Nodes.SetComment()); } }\n")]
    [InlineData("namespace Neemle.OrmLite { public sealed class MigrationBuilder { public void Add(Node op) { } } }\n"
        + "public static class C { public static void Run(Neemle.OrmLite.MigrationBuilder b) "
        + "{ b.Add(new DropFunction(\"f\")); } }\n")]
    public async Task A_lookalike_is_not_reported(string declarations) =>
        Assert.Empty(await Analyze("using System.Collections.Generic;\n" + Usings + declarations, ["review"]));

    [Theory(DisplayName = "in a runtime-named compilation only the one-node Add of a top-level node of the Nodes "
        + "namespace is read")]
    [InlineData("b.Add(new Neemle.OrmLite.Nodes.DropFunction(), 1);")]
    [InlineData("b.Add(new Neemle.OrmLite.Other.DropFunction());")]
    [InlineData("b.Add(new Neemle.OrmLite.Nodes.Outer.DropFunction());")]
    [InlineData("b.Add(new DropFunction());")]
    [InlineData("b.Push(new Neemle.OrmLite.Nodes.DropFunction());")]
    public async Task A_runtime_named_lookalike_is_not_reported(string statement) =>
        Assert.Empty(await Analyze(RuntimeNamed(statement), ["review"], Lookalike()));

    [Fact(DisplayName = "the runtime-named fixture reports the shape the library has")]
    public async Task The_runtime_named_fixture_can_report() =>
        Assert.Single(await Analyze(
            RuntimeNamed("b.Add(new Neemle.OrmLite.Nodes.DropFunction());"), ["review"], Lookalike()));

    private static string Consumer(string statement) =>
        Usings + "public static class C { public static void Run(MigrationBuilder b) { " + statement + " } }\n";

    private static string RuntimeNamed(string statement) =>
        "public sealed class DropFunction { }\n"
        + "namespace Neemle.OrmLite.Nodes { public sealed class DropFunction { } "
        + "public static class Outer { public sealed class DropFunction { } } }\n"
        + "namespace Neemle.OrmLite.Other { public sealed class DropFunction { } }\n"
        + "namespace Neemle.OrmLite { public sealed class MigrationBuilder { public void Add(object op) { } "
        + "public void Add(object op, int at) { } public void Push(object op) { } } }\n"
        + "public static class C { public static void Run(Neemle.OrmLite.MigrationBuilder b) { "
        + statement + " } }\n";

    private static CSharpCompilation Lookalike() => CSharpCompilation.Create(
        "Neemle.OrmLite.Runtime",
        references: GeneratorReferences.All.Where(r => !Path.GetFileName(r.Display)!.StartsWith(
            "Neemle.", StringComparison.Ordinal)),
        options: new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

    private static async Task<ImmutableArray<Diagnostic>> Analyze(
        string source, string[] providers, CSharpCompilation? shell = null)
    {
        shell ??= CSharpCompilation.Create(
            "AddedNodeConsumer",
            references: GeneratorReferences.All,
            options: new CSharpCompilationOptions(
                OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
        var compilation = shell.AddSyntaxTrees(
            CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.CSharp12)));
        Assert.Empty(compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
        var manifests = providers.Select(p => (AdditionalText)new Manifest(p)).ToImmutableArray();
        var options = new AnalyzerOptions(manifests, new Configuration(string.Join(",", providers)));
        var found = await compilation.WithAnalyzers([new CapabilityAnalyzer()], options).GetAnalyzerDiagnosticsAsync();
        Assert.DoesNotContain(found, d => d.Id == "AD0001");
        return [.. found.Where(d => d.Id == "ORMLITE016")];
    }

    private sealed class Manifest(string provider) : AdditionalText
    {
        public override string Path => "ormlite.capabilities." + provider + ".txt";

        public override SourceText? GetText(CancellationToken cancellationToken = default) =>
            SourceText.From("StoredFunction=None\n");
    }

    private sealed class Configuration(string providers) : AnalyzerConfigOptionsProvider
    {
        private readonly Bag _options = new(providers);

        public override AnalyzerConfigOptions GlobalOptions => _options;

        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => _options;

        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => _options;
    }

    private sealed class Bag(string providers) : AnalyzerConfigOptions
    {
        public override bool TryGetValue(string key, [NotNullWhen(true)] out string? value)
        {
            value = key == "build_property.OrmLiteProviders" ? providers : null;
            return value is not null;
        }
    }
}
