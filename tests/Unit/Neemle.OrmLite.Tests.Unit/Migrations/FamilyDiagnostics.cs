using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using Neemle.OrmLite.Generator;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// ORML-379: the generator and the analyzer run in this process over fixture sources, for the three family guard
// classes. ORMLITE016 (the capability analyzer, under a manifest that holds one capability as None) and ORMLITE017
// (the reversibility scan of a [Migration]) are the two tables that key on a builder member's SIMPLE NAME and fail
// OPEN: a name missing from them is silent, not an error. Nothing here is read from those tables.
internal static class FamilyDiagnostics
{
    private const string Header =
        "using System; using Neemle.OrmLite; using Neemle.OrmLite.Nodes; namespace Fixture;\n";

    private sealed class ManifestText(string provider, string text) : AdditionalText
    {
        public override string Path { get; } = "/assets/ormlite.capabilities." + provider + ".txt";

        public override SourceText GetText(CancellationToken cancellationToken = default) =>
            SourceText.From(text, Encoding.UTF8);
    }

    private sealed class Options(string providers) : AnalyzerConfigOptionsProvider
    {
        private sealed class Bag(string providers) : AnalyzerConfigOptions
        {
            public override bool TryGetValue(string key, [NotNullWhen(true)] out string? value)
            {
                value = key switch
                {
                    "build_property.OrmLiteProviders" => providers,
                    "build_property.OrmLiteDefaultTenant" => "ScopeId",
                    _ => null,
                };
                return value is not null;
            }
        }

        public override AnalyzerConfigOptions GlobalOptions { get; } = new Bag(providers);

        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => GlobalOptions;

        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => GlobalOptions;
    }

    private static CSharpCompilation Compile(string source) => CSharpCompilation.Create(
        "FamilyDiagnosticsFixture",
        [CSharpSyntaxTree.ParseText(Header + source, new CSharpParseOptions(LanguageVersion.CSharp12))],
        GeneratorReferences.All,
        new CSharpCompilationOptions(
            OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));

    private static string Mig(string reversibility, string body) =>
        $"[Migration(\"0001_Fixture\", Reversibility.{reversibility})] public sealed class Fixture : Migration "
        + "{ public override void Up(MigrationBuilder b) { " + body + " } }\n";

    // One capability None and the rest Native; with none, EVERY capability None (a member that needs any capability is
    // refused).
    private static string Manifest(string? none) =>
        string.Join("\n", Enum.GetValues<Capability>()
            .Select(c => c + "=" + (none is null || c.ToString() == none ? "None" : "Native"))) + "\n";

    // A crash of the analyzer or of a generator shows as AD0001 or CS8785, which an emptiness assertion cannot tell
    // from "nothing found".
    private static void AssertNoCrash(IEnumerable<Diagnostic> diagnostics)
    {
        var crashed = diagnostics.Where(d => d.Id is "AD0001" or "CS8785").Select(d => d.ToString()).ToList();
        Assert.True(crashed.Count == 0, string.Join("\n", crashed));
    }

    // The ORMLITE016 messages of a body, for a provider whose manifest holds the named capability as None. The fixture
    // must compile.
    internal static async Task<List<string>> CapabilityFindings(string body, string? none, string id = "ORMLITE016")
    {
        var analyzers = ImmutableArray.Create<DiagnosticAnalyzer>(new CapabilityAnalyzer());
        var options = new AnalyzerOptions([new ManifestText("review", Manifest(none))], new Options("review"));
        var compilation = Compile(Mig("Irreversible", body));
        var errors = compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToList();
        Assert.True(errors.Count == 0, string.Join("\n", errors));
        var diagnostics = await compilation.WithAnalyzers(analyzers, options).GetAnalyzerDiagnosticsAsync();
        AssertNoCrash(diagnostics);
        return diagnostics.Where(d => d.Id == id).Select(d => d.GetMessage()).ToList();
    }

    // The ORMLITE017 messages of a migration declared with the given Reversibility and no Down. The fixture must
    // compile.
    internal static List<string> ReversibilityFindings(string reversibility, string body)
    {
        var compilation = Compile(Mig(reversibility, body));
        var errors = compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error).ToList();
        Assert.True(errors.Count == 0, string.Join("\n", errors));
        var diagnostics = CSharpGeneratorDriver.Create(
                [new OrmGenerator().AsSourceGenerator(), new MigrationGenerator().AsSourceGenerator()], [], null,
                new Options(""))
            .RunGenerators(compilation).GetRunResult().Diagnostics;
        AssertNoCrash(diagnostics);
        return diagnostics.Where(d => d.Id == "ORMLITE017").Select(d => d.GetMessage()).ToList();
    }
}
