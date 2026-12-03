using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using Neemle.OrmLite.Generator;

namespace Neemle.OrmLite.Tests.Unit.InsertFromSelect;

// ORML-285 AC17 and CX3 on the Unit tier, the build-time side: the generator's scan counts an InsertSelect call as Unknown, so
// ORMLITE017 reports a Reversible declaration that holds one, and ORMLITE016 names ColumnValue.NewUuid for GeneratedUuid.
public sealed class InsertSelectScanTests
{
    private const string Header = "using System; using Neemle.OrmLite; using Neemle.OrmLite.Nodes; namespace Fixture;\n";

    private static readonly Lazy<MetadataReference[]> References = new(() =>
        (AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") as string ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Append(typeof(ViewAttribute).Assembly.Location)
            .Distinct(StringComparer.Ordinal)
            .Select(path => (MetadataReference)MetadataReference.CreateFromFile(path))
            .ToArray());

    private static string Mig(string name, string reversibility, string body) =>
        $"[Migration(\"0001_{name}\", Reversibility.{reversibility})] public sealed class {name} : Migration {{ public override void Up(MigrationBuilder b) {{ {body} }} }}\n";

    private static ImmutableArray<Diagnostic> Generate(string source) =>
        CSharpGeneratorDriver.Create([new OrmGenerator().AsSourceGenerator(), new MigrationGenerator().AsSourceGenerator()])
            .RunGenerators(CSharpCompilation.Create(
                "InsertSelectScanFixture", [CSharpSyntaxTree.ParseText(Header + source)], References.Value,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable)))
            .GetRunResult().Diagnostics;

    private const string Insert =
        "b.InsertSelect(\"t\", [\"a\"], SelectSource.From(\"src\", \"s\").Select(ColumnValue.Column(\"s\", \"a\")));";

    [Fact(DisplayName = "ORML-285 AC17 a Reversible migration that holds an InsertSelect is reported by name as unknown (no inverse can be derived)")]
    public void The_scan_lists_the_member()
    {
        var message = Assert.Single(Generate(Mig("Ins", "Reversible", Insert)).Where(d => d.Id == "ORMLITE017")).GetMessage();

        Assert.Contains("InsertSelect", message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "ORML-285 AC17 an Irreversible declaration is not reported")]
    public void Irreversible_is_silent()
    {
        Assert.DoesNotContain(Generate(Mig("Ins", "Irreversible", Insert)), d => d.Id == "ORMLITE017");
    }

    private const string Body = """
        var uuid = ColumnValue.NewUuid();
        var column = ColumnValue.Column("s", "a");
        """;

    [Fact(DisplayName = "ORML-285 CX3 ORMLITE016 names ColumnValue.NewUuid for GeneratedUuid on a provider without it, once, and leaves the qualified column alone")]
    public async Task The_uuid_term_is_diagnosed()
    {
        var found = await Findings(Body, "GeneratedUuid=None\n");

        var one = Assert.Single(found);
        Assert.Contains("'ColumnValue.NewUuid'", one, StringComparison.Ordinal);
        Assert.Contains("GeneratedUuid", one, StringComparison.Ordinal);
        Assert.Contains("provider 'review'", one, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "ORML-285 CX3 ORMLITE016 is silent when the provider holds GeneratedUuid, natively or emulated")]
    public async Task A_capable_provider_is_not_diagnosed()
    {
        Assert.Empty(await Findings(Body, "GeneratedUuid=Native\n"));
        Assert.Empty(await Findings(Body, "GeneratedUuid=Emulated\n"));
    }

    private static async Task<List<string>> Findings(string body, string manifest)
    {
        var platform = ((string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);
        var references = platform.Append(typeof(MigrationBuilder).Assembly.Location).Distinct(StringComparer.Ordinal)
            .Select(p => (MetadataReference)MetadataReference.CreateFromFile(p)).ToArray();
        var source = "using Neemle.OrmLite;\npublic static class Consumer {\n  public static void Run() {\n" + body + "\n  }\n}\n";
        var compilation = CSharpCompilation.Create(
            "InsertSelectCapabilityConsumer",
            [CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.CSharp12))],
            references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        var diagnostics = await compilation
            .WithAnalyzers([new CapabilityAnalyzer()], new AnalyzerOptions([new Manifest(manifest)], new Configuration()))
            .GetAnalyzerDiagnosticsAsync();

        return diagnostics.Where(d => d.Id == "ORMLITE016").Select(d => d.GetMessage()).ToList();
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
