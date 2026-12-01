using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using Neemle.OrmLite.Generator;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// ORML-282 on the Unit tier: the build-time diagnostics that know the new operation. ORMLITE016 refuses it for a provider
// that holds the capability as None; ORMLITE017 counts it as an operation with no inverse (Unknown), so a Reversible
// migration that holds it without a Down warns and an Irreversible one that holds only it does not.
public sealed class AlterColumnDiagnosticsTests
{
    private static readonly string[] Platform = ((string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") ?? "")
        .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);

    private static MetadataReference[] References() =>
        Platform.Append(typeof(MigrationBuilder).Assembly.Location).Distinct(StringComparer.Ordinal)
            .Select(p => (MetadataReference)MetadataReference.CreateFromFile(p)).ToArray();

    private const string Call = "b.AlterColumn(\"t\", \"c\", c => c.SetNotNull());";

    [Fact(DisplayName = "ORMLITE016 refuses the call for a provider that holds AlterColumn as None, and is silent for one that supports it")]
    public async Task Capability_diagnostic()
    {
        var source = "using Neemle.OrmLite;\npublic static class Consumer {\n  public static void Run(MigrationBuilder b) {\n" + Call + "\n  }\n}\n";
        var compilation = CSharpCompilation.Create(
            "AlterColumnConsumer", [CSharpSyntaxTree.ParseText(source)], References(), new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        async Task<List<string>> Findings(string manifest) => (await compilation
            .WithAnalyzers([new CapabilityAnalyzer()], new AnalyzerOptions([new Manifest(manifest)], new Bag("build_property.OrmLiteProviders", "review")))
            .GetAnalyzerDiagnosticsAsync()).Where(d => d.Id == "ORMLITE016").Select(d => d.GetMessage()).ToList();

        var refused = Assert.Single(await Findings("AlterColumn=None\n"));
        Assert.Contains("'MigrationBuilder.AlterColumn'", refused, StringComparison.Ordinal);
        Assert.Contains("AlterColumn", refused, StringComparison.Ordinal);
        Assert.Empty(await Findings("AlterColumn=Emulated\n"));
        Assert.Empty(await Findings("AlterColumn=Native\n"));
    }

    private static string Migration(string reversibility, string body) =>
        $"[Migration(\"0001_Alter\", Reversibility.{reversibility})] public sealed class Alter : Migration {{ public override void Up(MigrationBuilder b) => {body} }}\n";

    private static List<Diagnostic> Reversibility(string source)
    {
        var compilation = CSharpCompilation.Create(
            "UnitReversibilityFixture",
            [CSharpSyntaxTree.ParseText("using System; using Neemle.OrmLite; namespace Fixture;\n" + source)],
            References(),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
        var driver = CSharpGeneratorDriver.Create([new OrmGenerator().AsSourceGenerator(), new MigrationGenerator().AsSourceGenerator()], null, null, new Bag("build_property.OrmLiteDefaultTenant", "ScopeId"))
            .RunGenerators(compilation);
        return driver.GetRunResult().Diagnostics.Where(d => d.Id == "ORMLITE017").ToList();
    }

    [Fact(DisplayName = "ORMLITE017: a Reversible migration holding only a column change warns, naming the operation")]
    public void Reversible_warns()
    {
        var found = Assert.Single(Reversibility(Migration("Reversible", "b.AlterColumn(\"t\", \"c\", c => c.SetNotNull());")));

        Assert.Contains("AlterColumn", found.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("'Fixture.Alter'", found.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "ORMLITE017: an Irreversible migration holding only a column change is not reported as invertible")]
    public void Irreversible_is_honest()
    {
        Assert.Empty(Reversibility(Migration("Irreversible", "b.AlterColumn(\"t\", \"c\", c => c.SetNotNull());")));
    }

    private sealed class Manifest(string text) : AdditionalText
    {
        public override string Path => "ormlite.capabilities.review.txt";

        public override SourceText? GetText(CancellationToken cancellationToken = default) => SourceText.From(text);
    }

    private sealed class Bag(string key, string value) : AnalyzerConfigOptionsProvider
    {
        private sealed class Options(string key, string value) : AnalyzerConfigOptions
        {
            public override bool TryGetValue(string name, [NotNullWhen(true)] out string? found)
            {
                found = name == key ? value : null;
                return found is not null;
            }
        }

        private readonly Options _options = new(key, value);

        public override AnalyzerConfigOptions GlobalOptions => _options;

        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => _options;

        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => _options;
    }
}
