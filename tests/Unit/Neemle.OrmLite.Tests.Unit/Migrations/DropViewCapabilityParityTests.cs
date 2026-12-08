using System.Data.Common;
using System.Diagnostics.CodeAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using Neemle.OrmLite.Generator;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// §803 reviewer test of ORML-403 (FULL, round 1, F10-A3), admitted as written; the only edit is this header.
// Provenance: item ORML-403, pass FULL, round 1, finding F10-A3. The migration member DropView was listed as an
// ObjectMarker member although the node it builds requires no capability, so the analyzer refused at build time an
// operation the runner runs. Red on origin/main ed3ec0e0 at the analyzer assertion; green with the member removed.
public sealed class DropViewCapabilityParityTests
{
    // PostgreSQL as it renders, with ObjectMarker taken away.
    private sealed class NoMarkerProvider : ISqlProvider
    {
        private readonly ISqlProvider _inner = PostgresProvider.Instance;

        public string Id => "bare";

        public CapabilitySet Capabilities => _inner.Capabilities.With(Capability.ObjectMarker, Support.None);

        public ISerializer CreateSerializer() => _inner.CreateSerializer();

        public Node Lower(Node tree) => _inner.Lower(tree);

        public Task StampActorAsync(DbConnection connection, DbActorValue actor, CancellationToken ct) => Task.CompletedTask;
    }

    private static readonly NoMarkerProvider Bare = new();

    [Fact(DisplayName = "DropView requires no capability, so a provider without ObjectMarker must not be refused it at build time")]
    public async Task DropView_needs_no_capability_at_run_time()
    {
        var node = new DropView("v");

        Assert.Empty(node.Requires());
        DdlCompiler.RequireCapabilities(node, Bare);

        Assert.Empty(await Messages("b.DropView(\"v\");", "ObjectMarker"));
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
            "DropViewParityConsumer", [CSharpSyntaxTree.ParseText(source)], platform,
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
