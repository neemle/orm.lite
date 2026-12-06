using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using Neemle.OrmLite.Generator;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// Provenance (ORML-361, section 803 FULL, round 1, F10-A1): BuilderCapabilities.Of admits a member on the assembly
// NAME, so a compilation that is itself named like the runtime assembly reaches CustomFieldNeeds, which read
// TypeArguments[0] with no arity guard. A non-generic CustomFieldOf there threw, Roslyn reported AD0001 and the
// compilation lost ORMLITE016 for that member. The same crash class as PartialIndexLookalikeAssemblyTests.
public sealed class CustomFieldLookalikeAssemblyTests
{
    private const string RuntimeName = "Neemle.OrmLite.Runtime";

    [Theory(DisplayName = "a non-generic CustomFieldOf in a runtime-named compilation is no ORM operation")]
    [InlineData("var t = IndexTerm.CustomFieldOf(\"d\", \"k\");")]
    [InlineData("Func<string, string, IndexTerm> f = IndexTerm.CustomFieldOf;")]
    public async Task A_non_generic_lookalike_custom_field_term_is_ignored(string statement)
    {
        var diagnostics = await Analyze(
            "using System;\nusing Neemle.OrmLite;\n"
            + "namespace Neemle.OrmLite {\n"
            + "  public sealed class IndexTerm {\n"
            + "    public static IndexTerm CustomFieldOf(string entity, string name) => null;\n  }\n"
            + "}\n"
            + "public static class Consumer { public static void Run() { " + statement + " } }\n");

        Assert.DoesNotContain(diagnostics, d => d.Id is "AD0001" or "ORMLITE016");
    }

    private static async Task<ImmutableArray<Diagnostic>> Analyze(string source)
    {
        // No reference to the real library: the only IndexTerm in the compilation is the one the source declares,
        // and the compilation's own assembly carries the runtime assembly's name.
        var references = ((string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Where(p => !Path.GetFileName(p).StartsWith("Neemle.", StringComparison.Ordinal))
            .Select(p => (MetadataReference)MetadataReference.CreateFromFile(p))
            .ToArray();
        var compilation = CSharpCompilation.Create(
            RuntimeName,
            [CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.CSharp12))],
            references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        Assert.Empty(compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));

        // A capability the manifest does not list reads as None, so a surviving analyzer would report this member.
        var options = new AnalyzerOptions(
            [new Manifest("IndexExpression=None\nJsonDocument=None\n")], new Configuration());
        return await compilation.WithAnalyzers([new CapabilityAnalyzer()], options).GetAnalyzerDiagnosticsAsync();
    }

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
