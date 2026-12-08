using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using Neemle.OrmLite.Generator;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// ORML-277, the build-time side: ORMLITE016 names DropConstraint for a provider whose manifest says AlterConstraint None
// and the guarded AddForeignKey (a constant true ifNotExists) for one that says CatalogGuard None, and stays silent for
// false, for an argument that is not a constant and for the plain forms; ORMLITE017 reports DropConstraint as lossy. The
// generator and the analyzer run in this process over fixture sources.
public sealed class ConstraintGuardDiagnosticsTests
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
        "ConstraintGuardFixture", [CSharpSyntaxTree.ParseText(Header + source)], References.Value,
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

    [Fact(DisplayName = "DropConstraint is refused for a provider without AlterConstraint, by member and capability name")]
    public async Task Drop_constraint_needs_alter_constraint()
    {
        var found = Assert.Single(await Findings("b.DropConstraint(\"t\", \"c\", true);", "AlterConstraint"));

        Assert.Contains("'MigrationBuilder.DropConstraint'", found, StringComparison.Ordinal);
        Assert.Contains("AlterConstraint", found, StringComparison.Ordinal);
        Assert.Empty(await Findings("b.DropConstraint(\"t\", \"c\", true);", "CatalogGuard"));
    }

    [Fact(DisplayName = "a constant true ifNotExists on either long member needs CatalogGuard, named or positional")]
    public async Task Constant_true_needs_catalog_guard()
    {
        const string body = """
            string[] cols = { "a" };
            b.AddForeignKeyWithActions("fk", "t", "a", "p", "id", ifNotExists: true);
            b.AddForeignKeyWithActions("fk", "t", "a", "p", "id", null, null, true);
            b.AddCompositeForeignKey("fk", "t", cols, "p", cols, ifNotExists: true);
            """;

        var found = await Findings(body, "CatalogGuard");

        Assert.Equal(3, found.Count);
        Assert.Equal(
            2, found.Count(m => m.Contains("'MigrationBuilder.AddForeignKeyWithActions'", StringComparison.Ordinal)));
        Assert.Single(found, m => m.Contains("'MigrationBuilder.AddCompositeForeignKey'", StringComparison.Ordinal));
        Assert.All(found, m => Assert.Contains("CatalogGuard", m, StringComparison.Ordinal));
        Assert.Equal(3, (await Findings(body, "AlterConstraint")).Count);
    }

    [Fact(DisplayName = "false, an argument left out and an argument that is not a constant ask for no CatalogGuard")]
    public async Task Other_arguments_need_nothing()
    {
        const string body = """
            bool unknown = Environment.TickCount > 0;
            b.AddForeignKey("fk", "t", "a", "p", "id");
            b.AddForeignKeyWithActions("fk", "t", "a", "p", "id", ifNotExists: false);
            b.AddForeignKeyWithActions("fk", "t", "a", "p", "id", ifNotExists: unknown);
            """;

        Assert.Empty(await Findings(body, "CatalogGuard"));
        Assert.Equal(3, (await Findings(body, "AlterConstraint")).Count);
    }

    [Fact(DisplayName = "a guarded AddForeignKeyWithActions is not reversible: a Reversible declaration is reported by name for a named, a positional or a non-constant ifNotExists, and a plain or false one agrees")]
    public void The_scan_lists_the_guarded_add()
    {
        string Reported(string body) => Assert.Single(
            Generate(Mig("Guard", "Reversible", "{ " + body + " }")).Where(d => d.Id == "ORMLITE017")).GetMessage();
        bool Silent(string body) => !Generate(Mig("Plain", "Reversible", "{ " + body + " }")).Any(d => d.Id == "ORMLITE017");

        Assert.Contains("AddForeignKeyWithActions", Reported("b.AddForeignKeyWithActions(\"fk\", \"t\", \"a\", \"p\", \"id\", ifNotExists: true);"), StringComparison.Ordinal);
        Assert.Contains("AddForeignKeyWithActions", Reported("b.AddForeignKeyWithActions(\"fk\", \"t\", \"a\", \"p\", \"id\", null, null, true);"), StringComparison.Ordinal);
        Assert.Contains("AddForeignKeyWithActions", Reported("bool g = Environment.TickCount > 0; b.AddForeignKeyWithActions(\"fk\", \"t\", \"a\", \"p\", \"id\", ifNotExists: g);"), StringComparison.Ordinal);
        Assert.True(Silent("b.AddForeignKey(\"fk\", \"t\", \"a\", \"p\", \"id\");"));
        Assert.True(Silent("b.AddForeignKeyWithActions(\"fk\", \"t\", \"a\", \"p\", \"id\", ifNotExists: false);"));
        Assert.True(Silent("b.AddForeignKeyWithActions(\"fk\", \"t\", \"a\", \"p\", \"id\", null, null, false);"));
    }

    [Fact(DisplayName = "a migration that drops a constraint is not reversible: a Reversible declaration is reported by the member's name")]
    public void The_scan_lists_drop_constraint()
    {
        var found = Assert.Single(
            Generate(Mig("Drops", "Reversible", "=> b.AddForeignKey(\"fk\", \"t\", \"a\", \"p\", \"id\").DropConstraint(\"t\", \"c\", true);"))
                .Where(d => d.Id == "ORMLITE017"));

        Assert.Contains("DropConstraint", found.GetMessage(), StringComparison.Ordinal);
        Assert.DoesNotContain("AddForeignKey", found.GetMessage(), StringComparison.Ordinal);
    }
}
