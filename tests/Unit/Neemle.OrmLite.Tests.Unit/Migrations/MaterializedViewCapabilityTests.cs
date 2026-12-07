using System.Diagnostics.CodeAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using Neemle.OrmLite.Generator;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// §803 reviewer test of ORML-403 (FULL, round 1, F10-A2), admitted as written; the only edit is this header.
// Provenance: item ORML-403, pass FULL, round 1, finding F10-A2. A materialized view member (CreateView, CreateViews,
// DropViews with a definition whose Materialized is true) needs MaterializedView, which the analyzer never named while
// SQLite states MaterializedView=None: the build passed and the run refused. The three analyzer cases are red on
// origin/main ed3ec0e0 and green with the argument arm; the run-time case pins the refusal and is green on both.
public sealed class MaterializedViewCapabilityTests
{
    [Theory(DisplayName = "a materialized view member is refused at build time by MaterializedView")]
    [InlineData("b.CreateView(new ViewDefinition(\"v\", null!) { Materialized = true });")]
    [InlineData("b.CreateViews(new ViewDefinition(\"v\", null!) { Materialized = true });")]
    [InlineData("b.DropViews(new ViewDefinition(\"v\", null!) { Materialized = true });")]
    public async Task A_materialized_view_member_names_MaterializedView(string statement)
    {
        var messages = await Messages(statement, "MaterializedView");

        Assert.Single(messages, m => m.Contains("MaterializedView", StringComparison.Ordinal));
    }

    [Fact(DisplayName = "the refusal the analyzer misses is the one SQLite gives, named MaterializedView")]
    public void The_run_time_refusal_names_MaterializedView()
    {
        var node = new CreateView("v", null!) { Materialized = true };

        Assert.Equal([Capability.ObjectMarker, Capability.MaterializedView], node.Requires());

        var refusal = Assert.Throws<CapabilityNotSupportedException>(
            () => DdlCompiler.RequireCapabilities(node, SqliteProvider.Instance));

        Assert.Equal(Capability.MaterializedView, refusal.Capability);
        Assert.Equal("sqlite", refusal.Provider);
        Assert.Equal("CreateView", refusal.Node);
    }

    private static async Task<List<string>> Messages(string statement, params string[] none)
    {
        var source = "using System;\nusing Neemle.OrmLite;\nusing Neemle.OrmLite.Nodes;\n"
            + "public static class Consumer {\n"
            + "  public static void Run(MigrationBuilder b) {\n    " + statement + "\n  }\n}\n";
        var platform = ((string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Append(typeof(MigrationBuilder).Assembly.Location).Distinct(StringComparer.Ordinal)
            .Select(p => (MetadataReference)MetadataReference.CreateFromFile(p)).ToArray();
        var compilation = CSharpCompilation.Create(
            "MaterializedViewCapabilityConsumer", [CSharpSyntaxTree.ParseText(source)], platform,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        Assert.Empty(compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));

        var options = new AnalyzerOptions([new Manifest(Levels(none))], new Configuration());
        var all = await compilation.WithAnalyzers([new CapabilityAnalyzer()], options).GetAnalyzerDiagnosticsAsync();

        Assert.DoesNotContain(all, d => d.Id == "AD0001");
        return all.Where(d => d.Id == "ORMLITE016").Select(d => d.GetMessage()).ToList();
    }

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
