using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using Neemle.OrmLite.Generator;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// ORML-287, the build-time side (CX5): the migration scan classifies the three builder calls (ORMLITE017) and
// ORMLITE016 refuses a sequence for a provider whose manifest says None. The generator and the analyzer run in this
// process over fixture sources.
public sealed class RenameAndSequenceDiagnosticsTests
{
    private const string Header =
        "using System; using Neemle.OrmLite; using Neemle.OrmLite.Nodes; namespace Fixture;\n";

    private static readonly Lazy<MetadataReference[]> References = new(() =>
        (AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") as string ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Append(typeof(ViewAttribute).Assembly.Location)
            .Distinct(StringComparer.Ordinal)
            .Select(path => (MetadataReference)MetadataReference.CreateFromFile(path))
            .ToArray());

    private sealed class ManifestText(string provider, string text) : AdditionalText
    {
        public override string Path { get; } = "/assets/ormlite.capabilities." + provider + ".txt";

        public override SourceText GetText(CancellationToken cancellationToken = default) => SourceText.From(text, Encoding.UTF8);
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
        "SequenceFixture", [CSharpSyntaxTree.ParseText(Header + source)], References.Value,
        new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));

    private static string Mig(string name, string reversibility, string body) =>
        $"[Migration(\"0001_{name}\", Reversibility.{reversibility})] public sealed class {name} : Migration {{ public override void Up(MigrationBuilder b) {body} }}\n";

    private static string Manifest(string none) =>
        string.Join("\n", Enum.GetValues<Capability>().Select(c => c + "=" + (c.ToString() == none ? "None" : "Native"))) + "\n";

    private static ImmutableArray<Diagnostic> Generate(string source) =>
        CSharpGeneratorDriver.Create(
                [new OrmGenerator().AsSourceGenerator(), new MigrationGenerator().AsSourceGenerator()], [], null, new Options(""))
            .RunGenerators(Compile(source)).GetRunResult().Diagnostics;

    private static async Task<ImmutableArray<Diagnostic>> Analyze(string source, string providers, string none)
    {
        var analyzers = ImmutableArray.Create<DiagnosticAnalyzer>(new CapabilityAnalyzer());
        var options = new AnalyzerOptions([new ManifestText(providers, Manifest(none))], new Options(providers));
        return await Compile(source).WithAnalyzers(analyzers, options).GetAnalyzerDiagnosticsAsync();
    }

    private static List<Diagnostic> Only(ImmutableArray<Diagnostic> all, string id) => all.Where(d => d.Id == id).ToList();

    [Fact(DisplayName = "a Reversible migration of RenameTable and CreateSequence agrees with its operations; with DropSequence it is reported by name")]
    public void A_reversible_declaration_follows_the_classes()
    {
        var agreeing = Generate(Mig("Renames", "Reversible", "=> b.RenameTable(\"a\", \"b\").CreateSequence(\"s\", 5, 5);"));
        var found = Only(Generate(Mig("Drops", "Reversible", "=> b.RenameTable(\"a\", \"b\").DropSequence(\"s\");")), "ORMLITE017").Single();

        Assert.Empty(Only(agreeing, "ORMLITE017"));
        Assert.Contains("DropSequence", found.GetMessage(), StringComparison.Ordinal);
        Assert.DoesNotContain("RenameTable", found.GetMessage(), StringComparison.Ordinal);
    }

    [Theory(DisplayName = "an Irreversible migration holding only RenameTable or only CreateSequence is reported as needlessly irreversible, and one holding DropSequence is not")]
    [InlineData("b.RenameTable(\"a\", \"b\");", true)]
    [InlineData("b.CreateSequence(\"s\");", true)]
    [InlineData("b.DropSequence(\"s\");", false)]
    public void An_irreversible_declaration_follows_the_classes(string call, bool reported)
    {
        var found = Only(Generate(Mig("Declared", "Irreversible", "{ " + call + " }")), "ORMLITE017");

        Assert.Equal(reported, found.Count == 1);
    }

    [Fact(DisplayName = "ORMLITE016 names the member, Sequence and the provider for CreateSequence and DropSequence, and says nothing of RenameTable")]
    public async Task A_sequence_is_refused_for_a_provider_without_it()
    {
        const string source = @"
public static class Use
{
    public static void Make(MigrationBuilder b) => b.CreateSequence(""s"");
    public static void Drop(MigrationBuilder b) => b.DropSequence(""s"");
    public static void Rename(MigrationBuilder b) => b.RenameTable(""a"", ""b"");
}";

        var found = Only(await Analyze(source, "bare", "Sequence"), "ORMLITE016");

        Assert.Equal(2, found.Count);
        Assert.Contains(found, d => d.GetMessage().Contains("MigrationBuilder.CreateSequence", StringComparison.Ordinal));
        Assert.Contains(found, d => d.GetMessage().Contains("MigrationBuilder.DropSequence", StringComparison.Ordinal));
        Assert.All(found, d => Assert.Contains("Sequence", d.GetMessage(), StringComparison.Ordinal));
        Assert.All(found, d => Assert.Contains("'bare'", d.GetMessage(), StringComparison.Ordinal));
        Assert.All(found, d => Assert.Equal(DiagnosticSeverity.Error, d.Severity));
    }

    [Fact(DisplayName = "ORMLITE016 is silent for a provider whose manifest serves Sequence")]
    public async Task A_provider_with_sequences_is_not_refused()
    {
        const string source = @"
public static class Use { public static void Make(MigrationBuilder b) => b.CreateSequence(""s"").DropSequence(""s""); }";

        Assert.Empty(Only(await Analyze(source, "postgres", "None-of-them"), "ORMLITE016"));
    }
}
