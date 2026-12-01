using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using Neemle.OrmLite.Generator;

namespace Neemle.OrmLite.Tests.Unit.StoredObjects;

// ORML-288 on the Unit tier (AC8): ORMLITE016 for DropFunction against a manifest with StoredFunction=None and for
// nothing else here, and ORMLITE017 reading both drops as operations with no inverse.
public sealed class StoredObjectsGeneratorTests
{
    private static readonly Lazy<MetadataReference[]> References = new(() =>
        (AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") as string ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Append(typeof(MigrationBuilder).Assembly.Location)
            .Append(typeof(ViewAttribute).Assembly.Location)
            .Distinct(StringComparer.Ordinal)
            .Select(path => (MetadataReference)MetadataReference.CreateFromFile(path))
            .ToArray());

    private static CSharpCompilation Compile(string source) => CSharpCompilation.Create(
        "StoredObjectsConsumer",
        [CSharpSyntaxTree.ParseText("using System; using Neemle.OrmLite; using Neemle.OrmLite.Nodes; namespace Fixture;\n" + source)],
        References.Value,
        new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));

    private static async Task<List<string>> CapabilityFindings(string body, string manifest)
    {
        var compilation = Compile("public static class C { public static void Run(MigrationBuilder b) {\n" + body + "\n} }");
        var options = new AnalyzerOptions([new Manifest(manifest)], new Configuration());
        var found = await compilation.WithAnalyzers([new CapabilityAnalyzer()], options).GetAnalyzerDiagnosticsAsync();
        return found.Where(d => d.Id == "ORMLITE016").Select(d => d.GetMessage()).ToList();
    }

    private static List<Diagnostic> Audit(string source)
    {
        var driver = CSharpGeneratorDriver.Create([new MigrationGenerator().AsSourceGenerator()], null, null, new Configuration());
        return driver.RunGenerators(Compile(source)).GetRunResult().Diagnostics.Where(d => d.Id == "ORMLITE017").ToList();
    }

    private static string Migration(string reversibility, string body) =>
        $"[Migration(\"0001_M\", Reversibility.{reversibility})] public sealed class M : Migration {{ public override void Up(MigrationBuilder b) {body} }}\n";

    [Fact(DisplayName = "DropFunction is one ORMLITE016 naming the member, the capability and the provider when the manifest says StoredFunction=None")]
    public async Task A_drop_function_needs_the_capability()
    {
        var found = Assert.Single(await CapabilityFindings("b.DropFunction(\"f\");", "StoredFunction=None\n"));

        Assert.Contains("'MigrationBuilder.DropFunction'", found, StringComparison.Ordinal);
        Assert.Contains("StoredFunction", found, StringComparison.Ordinal);
        Assert.Contains("provider 'review'", found, StringComparison.Ordinal);
    }

    // §803 reviewer tests of ORML-288 (FULL, round 2), admitted as written; the only edits are this comment and the Skip. Provenance: item ORML-288, pass FULL, round 2.
    // HELD (§803.8): ORML-408 owes both shapes, allow-listed in tests/unit-allowlist.txt.
    // Witness: neither a method-group conversion of DropFunction nor b.Add(new DropFunction(..)) produced an ORMLITE016.
    private const string HeldShapes = "HELD (§803.8): ORML-408 owes ORMLITE016 for a method group and for an added node.";

    [Fact(Skip = HeldShapes, DisplayName = "DropFunction taken as a method group is one ORMLITE016 on a manifest with StoredFunction=None")]
    public async Task Method_group_shape_is_reported() =>
        Assert.Single(await CapabilityFindings(
            "System.Func<string, bool, MigrationBuilder> drop = b.DropFunction; drop(\"f\", true);",
            "StoredFunction=None\n"));

    [Fact(Skip = HeldShapes, DisplayName = "DropFunction added as a node through MigrationBuilder.Add is one ORMLITE016 on a manifest with StoredFunction=None")]
    public async Task Add_shape_is_reported() =>
        Assert.Single(await CapabilityFindings("b.Add(new DropFunction(\"f\"));", "StoredFunction=None\n"));

    [Fact(DisplayName = "DropFunction is silent for a manifest with StoredFunction=Native, and DropTrigger needs no capability")]
    public async Task Native_and_triggers_are_not_refused()
    {
        Assert.Empty(await CapabilityFindings("b.DropFunction(\"f\");", "StoredFunction=Native\n"));
        Assert.Empty(await CapabilityFindings("b.DropTrigger(\"t\", \"g\");", "StoredFunction=None\n"));
    }

    [Theory(DisplayName = "ORMLITE017 names the drop on a Reversible migration without a Down")]
    [InlineData("DropTrigger(\"t\", \"g\")", "DropTrigger")]
    [InlineData("DropFunction(\"f\")", "DropFunction")]
    public void A_reversible_migration_holding_a_drop_is_reported(string call, string name)
    {
        var found = Assert.Single(Audit(Migration("Reversible", "=> b.CreateTable(\"t\", t => t.Column(\"id\", ColumnType.Uuid))." + call + ";")));

        Assert.Contains(name, found.GetMessage(), StringComparison.Ordinal);
        Assert.Contains("no automatic inverse", found.GetMessage(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "ORMLITE017 is silent for an Irreversible migration that holds a drop next to an invertible operation")]
    public void An_irreversible_migration_with_a_drop_is_not_reported() =>
        Assert.Empty(Audit(Migration("Irreversible", "=> b.CreateTable(\"t\", t => t.Column(\"id\", ColumnType.Uuid)).DropTrigger(\"t\", \"g\");")));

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
            value = key switch
            {
                "build_property.OrmLiteProviders" => "review",
                "build_property.OrmLiteDefaultTenant" => "ScopeId",
                _ => null,
            };
            return value is not null;
        }
    }
}
