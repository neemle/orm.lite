using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using Neemle.OrmLite.Generator;

namespace Neemle.OrmLite.Tests.Unit.UniqueConstraints;

// ORML-286, the build-time side: ORMLITE016 names AddUniqueConstraint for a provider whose manifest says AlterConstraint None
// and, for a constant true ifNotExists, for one that says CatalogGuard None, and stays silent for false, for an argument that
// is not a constant and for the plain forms; ORMLITE017 reports a guarded AddUniqueConstraint (named or fourth positional) as
// not reversible and counts the plain one as reversible. The generator and the analyzer run in this process over fixtures.
public sealed class UniqueConstraintDiagnosticsTests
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
        "UniqueConstraintFixture", [CSharpSyntaxTree.ParseText(Header + source)], References.Value,
        new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));

    private static string Mig(string name, string reversibility, string body) =>
        $"[Migration(\"0001_{name}\", Reversibility.{reversibility})] public sealed class {name} : Migration {{ public override void Up(MigrationBuilder b) {body} }}\n";

    private static string Manifest(string none) =>
        string.Join("\n", Enum.GetValues<Capability>().Select(c => c + "=" + (c.ToString() == none ? "None" : "Native"))) + "\n";

    private static ImmutableArray<Diagnostic> Generate(string source) =>
        CSharpGeneratorDriver.Create(
                [new OrmGenerator().AsSourceGenerator(), new MigrationGenerator().AsSourceGenerator()], [], null, new Options(""))
            .RunGenerators(Compile(source)).GetRunResult().Diagnostics;

    private static async Task<List<string>> Findings(string body, string none)
    {
        var source = Mig("Guards", "Irreversible", "{ " + body + " }");
        var analyzers = ImmutableArray.Create<DiagnosticAnalyzer>(new CapabilityAnalyzer());
        var options = new AnalyzerOptions([new ManifestText("review", Manifest(none))], new Options("review"));
        var compilation = Compile(source);
        Assert.Empty(compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
        return (await compilation.WithAnalyzers(analyzers, options).GetAnalyzerDiagnosticsAsync())
            .Where(d => d.Id == "ORMLITE016").Select(d => d.GetMessage()).ToList();
    }

    [Fact(DisplayName = "AddUniqueConstraint is refused for a provider without AlterConstraint, by member and capability name, on both members")]
    public async Task Add_needs_alter_constraint()
    {
        const string body = """
            b.AddUniqueConstraint("t", "uq", "a");
            b.AddUniqueConstraint("t", "uq", new[] { "a", "b" });
            """;

        var found = await Findings(body, "AlterConstraint");

        Assert.Equal(2, found.Count);
        Assert.All(found, m => Assert.Contains("'MigrationBuilder.AddUniqueConstraint'", m, StringComparison.Ordinal));
        Assert.All(found, m => Assert.Contains("AlterConstraint", m, StringComparison.Ordinal));
        Assert.Empty(await Findings(body, "CatalogGuard"));
    }

    [Fact(DisplayName = "a constant true ifNotExists on either member needs CatalogGuard, named or fourth positional")]
    public async Task Constant_true_needs_catalog_guard()
    {
        const string body = """
            string[] cols = { "a" };
            b.AddUniqueConstraint("t", "uq", "a", ifNotExists: true);
            b.AddUniqueConstraint("t", "uq", "a", true);
            b.AddUniqueConstraint("t", "uq", cols, ifNotExists: true);
            b.AddUniqueConstraint("t", "uq", cols, true);
            """;

        var found = await Findings(body, "CatalogGuard");

        Assert.Equal(4, found.Count);
        Assert.All(found, m => Assert.Contains("CatalogGuard", m, StringComparison.Ordinal));
        Assert.Equal(4, (await Findings(body, "AlterConstraint")).Count);
    }

    [Fact(DisplayName = "false, an argument left out and an argument that is not a constant ask for no CatalogGuard")]
    public async Task Other_arguments_need_nothing()
    {
        const string body = """
            bool unknown = Environment.TickCount > 0;
            b.AddUniqueConstraint("t", "uq", "a");
            b.AddUniqueConstraint("t", "uq", "a", ifNotExists: false);
            b.AddUniqueConstraint("t", "uq", "a", unknown);
            b.AddUniqueConstraint("t", "uq", "a", ifNotExists: unknown);
            """;

        Assert.Empty(await Findings(body, "CatalogGuard"));
        Assert.Equal(4, (await Findings(body, "AlterConstraint")).Count);
    }

    [Fact(DisplayName = "a guarded AddUniqueConstraint is not reversible (named, fourth positional or not a constant); a plain or false one agrees with Reversible; the fourth position is not the eighth")]
    public void The_scan_lists_the_guarded_add()
    {
        string Reported(string body) => Assert.Single(
            Generate(Mig("Guard", "Reversible", "{ " + body + " }")).Where(d => d.Id == "ORMLITE017")).GetMessage();
        bool Silent(string body) => !Generate(Mig("Plain", "Reversible", "{ " + body + " }")).Any(d => d.Id == "ORMLITE017");

        Assert.Contains("AddUniqueConstraint", Reported("b.AddUniqueConstraint(\"t\", \"uq\", \"a\", ifNotExists: true);"), StringComparison.Ordinal);
        Assert.Contains("AddUniqueConstraint", Reported("b.AddUniqueConstraint(\"t\", \"uq\", \"a\", true);"), StringComparison.Ordinal);
        Assert.Contains("AddUniqueConstraint", Reported("bool g = Environment.TickCount > 0; b.AddUniqueConstraint(\"t\", \"uq\", new[] { \"a\" }, g);"), StringComparison.Ordinal);
        Assert.True(Silent("b.AddUniqueConstraint(\"t\", \"uq\", \"a\");"));
        Assert.True(Silent("b.AddUniqueConstraint(\"t\", \"uq\", \"a\", false);"));
        Assert.True(Silent("b.AddUniqueConstraint(\"t\", \"uq\", \"a\", ifNotExists: false).AddForeignKey(\"fk\", \"t\", \"a\", \"p\", \"id\");"));
    }

    [Fact(DisplayName = "a migration that holds only plain AddUniqueConstraint calls is reversible, so an Irreversible declaration is not contradicted by the scan and a Reversible one is not reported")]
    public void The_scan_counts_the_plain_add()
    {
        Assert.DoesNotContain(
            Generate(Mig("Plain", "Reversible", "=> b.AddUniqueConstraint(\"t\", \"uq\", \"a\");")), d => d.Id == "ORMLITE017");
        Assert.DoesNotContain(
            Generate(Mig("Table", "Reversible", "=> b.CreateTable(\"t\", t => t.Column(\"a\", ColumnType.Int32, nullable: false).PrimaryKey(\"a\").Unique(\"uq\", \"a\"));")),
            d => d.Id == "ORMLITE017");
    }
}
