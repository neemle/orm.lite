// §803 reviewer test (ORML-283, FULL, round 1); placed as proposed. The only edits are this header, the Held constant and its use; the
// held tests are allow-listed in tests/unit-allowlist.txt (HELD per §803.8, routing item named in the constant).
// One analyzer-forced mechanical form besides: Assert.Equal(1, count) became Assert.Single (same assertion).
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using Neemle.OrmLite.Generator;
using Neemle.OrmLite.Tests.Unit.Maintenance;

namespace Neemle.OrmLite.Tests.Unit.Comments;

public sealed class CommentDiagnosticAdviceTests
{
    private const string Held = "HELD (§803.8): ORML-401 owes ORMLITE016 advice for members with no alternative";

    private const string Source = """
        using Neemle.OrmLite;
        namespace Fixture;
        public static class Use
        {
            public static void Table(MigrationBuilder b) => b.SetTableComment("t", "x");
        }
        """;

    private static readonly Lazy<MetadataReference[]> References = new(() =>
        (AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") as string ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Append(typeof(MigrationBuilder).Assembly.Location)
            .Distinct(StringComparer.Ordinal)
            .Select(path => (MetadataReference)MetadataReference.CreateFromFile(path))
            .ToArray());

    private sealed class ManifestText(string provider, string text) : AdditionalText
    {
        public override string Path { get; } = "/assets/ormlite.capabilities." + provider + ".txt";

        public override SourceText GetText(CancellationToken cancellationToken = default) => SourceText.From(text, Encoding.UTF8);
    }

    private sealed class ConfigOptions(string providers) : AnalyzerConfigOptionsProvider
    {
        private sealed class Bag(string providers) : AnalyzerConfigOptions
        {
            public override bool TryGetValue(string key, [NotNullWhen(true)] out string? value)
            {
                value = key == "build_property.OrmLiteProviders" ? providers : null;
                return value is not null;
            }
        }

        public override AnalyzerConfigOptions GlobalOptions { get; } = new Bag(providers);

        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => GlobalOptions;

        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => GlobalOptions;
    }

    private static ManifestText Shipped(string folder, string provider) => new(provider, File.ReadAllText(
        System.IO.Path.Combine(Repository.Root, "src", folder, "assets", "ormlite.capabilities." + provider + ".txt")));

    private static async Task<List<Diagnostic>> RunAsync(string providers)
    {
        var compilation = CSharpCompilation.Create(
            "CommentAdviceFixture", [CSharpSyntaxTree.ParseText(Source)], References.Value,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
        var withAnalyzers = compilation.WithAnalyzers(
            ImmutableArray.Create<DiagnosticAnalyzer>(new CapabilityAnalyzer()),
            new AnalyzerOptions([Shipped("Sqlite", "sqlite"), Shipped("Postgres", "postgres")], new ConfigOptions(providers)));
        return (await withAnalyzers.GetAnalyzerDiagnosticsAsync()).Where(d => d.Id == "ORMLITE016").ToList();
    }

    [Fact(DisplayName = "ORMLITE016 on a comment member does not tell the author to use another member, which is no remedy for it", Skip = Held)]
    public async Task The_advice_names_no_other_member()
    {
        var found = await RunAsync("sqlite");

        var only = Assert.Single(found);
        Assert.DoesNotContain("Use another member", only.GetMessage(), StringComparison.Ordinal);
    }
}
