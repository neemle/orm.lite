using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using Neemle.OrmLite.Generator;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// Provenance (ORML-361, section 803 FULL, round 1, F10-A4): CapabilityAnalyzer reports once per refusing provider, and
// no harness named two providers, so that loop was untested. CapabilityManifest.ProviderIds splits on ';' ',' and ' '.
public sealed class TwoProviderCapabilityTests
{
    [Fact(DisplayName = "one call is reported once for every provider of the project that refuses the capability")]
    public async Task Every_refusing_provider_is_named()
    {
        var messages = await Messages("b.DropFunction(\"f\");", "review", "review2");

        Assert.Equal(2, messages.Count);
        Assert.Single(messages, m => m.Contains("provider 'review'", StringComparison.Ordinal));
        Assert.Single(messages, m => m.Contains("provider 'review2'", StringComparison.Ordinal));
    }

    private static async Task<List<string>> Messages(string statement, params string[] providers)
    {
        var source = "using System;\nusing Neemle.OrmLite;\nusing Neemle.OrmLite.Nodes;\n"
            + "public static class Consumer {\n"
            + "  public static void Run(MigrationBuilder b) {\n    " + statement + "\n  }\n}\n";
        var platform = ((string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Append(typeof(MigrationBuilder).Assembly.Location).Distinct(StringComparer.Ordinal)
            .Select(p => (MetadataReference)MetadataReference.CreateFromFile(p)).ToArray();
        var compilation = CSharpCompilation.Create(
            "TwoProviderConsumer", [CSharpSyntaxTree.ParseText(source)], platform,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        Assert.Empty(compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));

        var levels = string.Concat(Enum.GetValues<Capability>().Select(
            c => c + "=" + (c == Capability.StoredFunction ? "None" : "Native") + "\n"));
        var options = new AnalyzerOptions(
            providers.Select(p => (AdditionalText)new Manifest("ormlite.capabilities." + p + ".txt", levels))
                .ToImmutableArray(),
            new Configuration(string.Join(",", providers)));
        var all = await compilation.WithAnalyzers([new CapabilityAnalyzer()], options).GetAnalyzerDiagnosticsAsync();

        Assert.DoesNotContain(all, d => d.Id == "AD0001");
        return all.Where(d => d.Id == "ORMLITE016").Select(d => d.GetMessage()).ToList();
    }

    private sealed class Manifest(string path, string text) : AdditionalText
    {
        public override string Path => path;

        public override SourceText? GetText(CancellationToken cancellationToken = default) => SourceText.From(text);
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
