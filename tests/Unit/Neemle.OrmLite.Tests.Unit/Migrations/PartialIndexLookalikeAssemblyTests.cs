using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using Neemle.OrmLite.Generator;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// ORML-279 on the Unit tier: BuilderCapabilities decides that CreateIndex or CreateUniqueIndex is a filtered overload only
// for a member of the runtime assembly whose last parameter is an array of that assembly's IndexCondition. A compilation
// that is itself named like the runtime assembly and declares a CreateIndex without parameters has no last parameter to
// inspect; it must be treated as no ORM operation, not crash the analyzer (AD0001).
public sealed class PartialIndexLookalikeAssemblyTests
{
    private const string RuntimeName = "Neemle.OrmLite.Runtime";

    [Theory(DisplayName = "a member without parameters in an assembly named like the runtime is not a filtered index and does not crash the analyzer")]
    [InlineData("CreateIndex")]
    [InlineData("CreateUniqueIndex")]
    public async Task A_parameterless_member_of_a_runtime_named_assembly_is_ignored(string member)
    {
        var diagnostics = await Analyze(
            "namespace Neemle.OrmLite {\n"
            + "  public readonly struct IndexCondition { }\n"
            + "  public sealed class MigrationBuilder { public void " + member + "() { } }\n"
            + "}\n"
            + "public static class Consumer { public static void Run() { new Neemle.OrmLite.MigrationBuilder()." + member + "(); } }\n");

        Assert.DoesNotContain(diagnostics, d => d.Id is "AD0001" or "ORMLITE016");
    }

    [Theory(DisplayName = "a member whose last parameter is not an array of the assembly's IndexCondition is not a filtered index, even in an assembly named like the runtime")]
    [InlineData("CreateIndex", "string[] columns")]
    [InlineData("CreateUniqueIndex", "string name, string table, string[] columns")]
    [InlineData("CreateIndex", "IndexCondition filter")]
    public async Task A_member_without_a_filter_array_is_ignored(string member, string parameters)
    {
        var args = string.Join(", ", parameters.Split(',').Select(p => p.Contains("IndexCondition", StringComparison.Ordinal) ? "default" : "null"));
        var diagnostics = await Analyze(
            "namespace Neemle.OrmLite {\n"
            + "  public readonly struct IndexCondition { }\n"
            + "  public sealed class MigrationBuilder { public void " + member + "(" + parameters + ") { } }\n"
            + "}\n"
            + "public static class Consumer { public static void Run() { new Neemle.OrmLite.MigrationBuilder()." + member + "(" + args + "); } }\n");

        Assert.DoesNotContain(diagnostics, d => d.Id is "AD0001" or "ORMLITE016");
    }

    [Fact(DisplayName = "a member whose last parameter is an array of the assembly's IndexCondition is a filtered index and is refused for a provider without PartialIndex")]
    public async Task A_member_with_a_filter_array_is_refused()
    {
        var diagnostics = await Analyze(
            "namespace Neemle.OrmLite {\n"
            + "  public readonly struct IndexCondition { }\n"
            + "  public sealed class MigrationBuilder { public void CreateIndex(string[] columns, params IndexCondition[] filter) { } }\n"
            + "}\n"
            + "public static class Consumer { public static void Run() { new Neemle.OrmLite.MigrationBuilder().CreateIndex(null, default(Neemle.OrmLite.IndexCondition)); } }\n");

        Assert.DoesNotContain(diagnostics, d => d.Id == "AD0001");
        var refusal = Assert.Single(diagnostics, d => d.Id == "ORMLITE016");
        Assert.Contains("PartialIndex", refusal.GetMessage(), StringComparison.Ordinal);
    }

    private static async Task<ImmutableArray<Diagnostic>> Analyze(string source)
    {
        // No reference to the real library: the only MigrationBuilder in the compilation is the one the source declares,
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

        var options = new AnalyzerOptions([new Manifest()], new Configuration());
        return await compilation.WithAnalyzers([new CapabilityAnalyzer()], options).GetAnalyzerDiagnosticsAsync();
    }

    private sealed class Manifest : AdditionalText
    {
        public override string Path => "ormlite.capabilities.review.txt";

        public override SourceText? GetText(CancellationToken cancellationToken = default) => SourceText.From("PartialIndex=None\n");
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
