using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using Neemle.OrmLite.Generator;

namespace Neemle.OrmLite.Tests.Unit.CheckConstraints;

// ORML-281, the build-time side: ORMLITE016 names AddCheckConstraint for a provider whose manifest says AlterConstraint None and, for
// a constant true ifNotExists, for one that says CatalogGuard None, and DropCheckConstraint for AlterConstraint None; it stays silent
// for false, for an argument that is not a constant and for the plain forms; ORMLITE017 reports a guarded AddCheckConstraint (named or
// fourth positional) as not reversible, counts the plain one as reversible and lists DropCheckConstraint as lossy. The generator and
// the analyzer run in this process over fixtures.
public sealed class CheckConstraintDiagnosticsTests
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
        "CheckConstraintFixture", [CSharpSyntaxTree.ParseText(Header + source)], References.Value,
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

    [Fact(DisplayName = "AddCheckConstraint and DropCheckConstraint are refused for a provider without AlterConstraint, by member and capability name")]
    public async Task Members_need_alter_constraint()
    {
        const string body = """
            b.AddCheckConstraint("t", "ck", ColumnPredicate.IsNotNull(ColumnValue.Column("a")));
            b.DropCheckConstraint("t", "ck");
            b.DropCheckConstraint("t", "ck", ifExists: true);
            """;

        var found = await Findings(body, "AlterConstraint");

        Assert.Equal(3, found.Count);
        Assert.Single(found, m => m.Contains("'MigrationBuilder.AddCheckConstraint'", StringComparison.Ordinal));
        Assert.Equal(2, found.Count(m => m.Contains("'MigrationBuilder.DropCheckConstraint'", StringComparison.Ordinal)));
        Assert.All(found, m => Assert.Contains("AlterConstraint", m, StringComparison.Ordinal));
        Assert.Empty(await Findings(body, "CatalogGuard"));
    }

    [Fact(DisplayName = "a constant true ifNotExists on AddCheckConstraint needs CatalogGuard, named or fourth positional; a drop with ifExists asks for no CatalogGuard")]
    public async Task Constant_true_needs_catalog_guard()
    {
        const string body = """
            var p = ColumnPredicate.IsNotNull(ColumnValue.Column("a"));
            b.AddCheckConstraint("t", "ck", p, ifNotExists: true);
            b.AddCheckConstraint("t", "ck", p, true);
            b.DropCheckConstraint("t", "ck", true);
            """;

        var found = await Findings(body, "CatalogGuard");

        Assert.Equal(2, found.Count);
        Assert.All(found, m => Assert.Contains("CatalogGuard", m, StringComparison.Ordinal));
        Assert.Equal(3, (await Findings(body, "AlterConstraint")).Count);
    }

    [Fact(DisplayName = "false, an argument left out and an argument that is not a constant ask for no CatalogGuard")]
    public async Task Other_arguments_need_nothing()
    {
        const string body = """
            bool unknown = Environment.TickCount > 0;
            var p = ColumnPredicate.IsNotNull(ColumnValue.Column("a"));
            b.AddCheckConstraint("t", "ck", p);
            b.AddCheckConstraint("t", "ck", p, ifNotExists: false);
            b.AddCheckConstraint("t", "ck", p, unknown);
            b.AddCheckConstraint("t", "ck", p, ifNotExists: unknown);
            """;

        Assert.Empty(await Findings(body, "CatalogGuard"));
        Assert.Equal(4, (await Findings(body, "AlterConstraint")).Count);
    }

    [Fact(DisplayName = "a guarded AddCheckConstraint is not reversible (named, fourth positional or not a constant); a plain or false one agrees with Reversible; the fourth position is not the eighth")]
    public void The_scan_lists_the_guarded_add()
    {
        const string p = "var p = ColumnPredicate.IsNotNull(ColumnValue.Column(\"a\")); ";
        string Reported(string body) => Assert.Single(
            Generate(Mig("Guard", "Reversible", "{ " + p + body + " }")).Where(d => d.Id == "ORMLITE017")).GetMessage();
        bool Silent(string body) => !Generate(Mig("Plain", "Reversible", "{ " + p + body + " }")).Any(d => d.Id == "ORMLITE017");

        Assert.Contains("AddCheckConstraint", Reported("b.AddCheckConstraint(\"t\", \"ck\", p, ifNotExists: true);"), StringComparison.Ordinal);
        Assert.Contains("AddCheckConstraint", Reported("b.AddCheckConstraint(\"t\", \"ck\", p, true);"), StringComparison.Ordinal);
        Assert.Contains("AddCheckConstraint", Reported("bool g = Environment.TickCount > 0; b.AddCheckConstraint(\"t\", \"ck\", p, g);"), StringComparison.Ordinal);
        Assert.True(Silent("b.AddCheckConstraint(\"t\", \"ck\", p);"));
        Assert.True(Silent("b.AddCheckConstraint(\"t\", \"ck\", p, false);"));
        Assert.True(Silent("b.AddCheckConstraint(\"t\", \"ck\", p, ifNotExists: false).AddForeignKey(\"fk\", \"t\", \"a\", \"p\", \"id\");"));
    }

    [Fact(DisplayName = "a migration that holds only plain AddCheckConstraint calls, or a CreateTable with checks, is reversible; DropCheckConstraint is lossy and contradicts a Reversible declaration")]
    public void The_scan_counts_the_plain_add_and_the_lossy_drop()
    {
        Assert.DoesNotContain(
            Generate(Mig("Plain", "Reversible", "=> b.AddCheckConstraint(\"t\", \"ck\", ColumnPredicate.IsNotNull(ColumnValue.Column(\"a\")));")), d => d.Id == "ORMLITE017");
        Assert.DoesNotContain(
            Generate(Mig("Table", "Reversible", "=> b.CreateTable(\"t\", t => t.Column(\"a\", ColumnType.Int32).Check(\"ck\", ColumnPredicate.Always()).ColumnCheck(\"a\", \"ck2\", ColumnPredicate.Always()));")),
            d => d.Id == "ORMLITE017");
        var lossy = Assert.Single(Generate(Mig("Drop", "Reversible", "=> b.DropCheckConstraint(\"t\", \"ck\");")).Where(d => d.Id == "ORMLITE017"));
        Assert.Contains("DropCheckConstraint", lossy.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a migration declared Irreversible whose Up holds only a plain AddCheckConstraint is reported: every operation has an automatic inverse")]
    public void The_scan_counts_the_plain_add_as_invertible()
    {
        var finding = Assert.Single(
            Generate(Mig("Only", "Irreversible", "=> b.AddCheckConstraint(\"t\", \"ck\", ColumnPredicate.IsNotNull(ColumnValue.Column(\"a\")));")).Where(d => d.Id == "ORMLITE017"));
        Assert.Contains("every operation of its Up has an automatic inverse", finding.GetMessage(), StringComparison.Ordinal);
    }
}
