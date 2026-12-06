// Provenance: ORML-401, section 803 FULL, round 1 (F10-M1). The remedy of ORMLITE016 is chosen by capability and by
// member: PartialIndex has a sibling at CreateIndex (the unfiltered overload) but none at LiveOnlyConversionDdl.
using System.Diagnostics.CodeAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using Neemle.OrmLite.Generator;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

public sealed class LiveOnlyConversionRemedyTests
{
    private const string Guard =
        "Take 'review' out of OrmLiteProviders, or guard the call for that provider and suppress ORMLITE016 around it.";

    private const string Sibling = "Use another member or take 'review' out of OrmLiteProviders.";

    [Theory(DisplayName = "the live-only conversion helpers have no sibling: PartialIndex there gets the guard remedy")]
    [InlineData("Up")]
    [InlineData("Down")]
    public async Task The_conversion_helpers_get_the_guard_remedy_for_partial_index(string member)
    {
        var message = Assert.Single(await Messages(
            "LiveOnlyConversionDdl." + member
            + "(\"t\", new[] { \"a\" }, \"deleted_at\", \"ix_t\", \"ix_t_live\", false, \"0100_x\");",
            "PartialIndex"));

        Assert.Contains("'LiveOnlyConversionDdl." + member + "' needs the PartialIndex capability", message);
        Assert.EndsWith(Guard, message, StringComparison.Ordinal);
        Assert.DoesNotContain("another member", message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a filtered CreateIndex has a sibling (the unfiltered overload) and keeps the sibling remedy")]
    public async Task A_filtered_index_keeps_the_sibling_remedy()
    {
        var message = Assert.Single(await Messages(
            "b.CreateIndex(\"i\", \"t\", new[] { \"a\" }, IndexCondition.Null(\"d\"));", "PartialIndex"));

        Assert.EndsWith(Sibling, message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a consumer type that reuses the conversion helper's name keeps the sibling remedy")]
    public async Task A_lookalike_helper_keeps_the_sibling_remedy()
    {
        const string Lookalike = "namespace Neemle.OrmLite {\n  public static class LiveOnlyConversionDdl {\n"
            + "    [RequiresCapability(Capability.PartialIndex)]\n    public static void Up() { }\n  }\n}\n";

        var message = Assert.Single(
            await MessagesWith("Neemle.OrmLite.LiveOnlyConversionDdl.Up();", Lookalike, "PartialIndex"));

        Assert.EndsWith(Sibling, message, StringComparison.Ordinal);
    }

    private static Task<List<string>> Messages(string statement, params string[] none) =>
        MessagesWith(statement, "", none);

    private static async Task<List<string>> MessagesWith(string statement, string types, params string[] none)
    {
        var source = "using System;\nusing Neemle.OrmLite;\nusing Neemle.OrmLite.Nodes;\n" + types
            + "public static class Consumer {\n"
            + "  public static void Run(MigrationBuilder b) {\n    " + statement + "\n  }\n}\n";
        var platform = ((string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Append(typeof(MigrationBuilder).Assembly.Location).Distinct(StringComparer.Ordinal)
            .Select(p => (MetadataReference)MetadataReference.CreateFromFile(p)).ToArray();
        var compilation = CSharpCompilation.Create(
            "LiveOnlyConversionRemedyConsumer", [CSharpSyntaxTree.ParseText(source)], platform,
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
