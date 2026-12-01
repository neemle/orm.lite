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

// ORML-283: ORMLITE016 on the four builder members, for a project that names a provider whose manifest says None. The
// manifests are the ones the packages ship.
public sealed class CommentDiagnosticsTests
{
    private const string Source = """
        using Neemle.OrmLite;
        using Neemle.OrmLite.Nodes;
        namespace Fixture;
        public static class Use
        {
            public static void Table(MigrationBuilder b) { b.SetTableComment("t", "x"); b.SetTableComment("t", null, PriorComment.Absent); }
            public static void Column(MigrationBuilder b) { b.SetColumnComment("t", "c", "x"); b.SetColumnComment("t", "c", null, PriorComment.Was("old")); }
            public static void Fine(MigrationBuilder b) => b.DropTable("t");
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

    private sealed class Options(string providers) : AnalyzerConfigOptionsProvider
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
            "CommentDiagnosticsFixture", [CSharpSyntaxTree.ParseText(Source)], References.Value,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
        var withAnalyzers = compilation.WithAnalyzers(
            ImmutableArray.Create<DiagnosticAnalyzer>(new CapabilityAnalyzer()),
            new AnalyzerOptions([Shipped("Sqlite", "sqlite"), Shipped("Postgres", "postgres")], new Options(providers)));
        return (await withAnalyzers.GetAnalyzerDiagnosticsAsync()).Where(d => d.Id == "ORMLITE016").ToList();
    }

    [Fact(DisplayName = "ORMLITE016 is an Error on each of the four comment members, both overloads, for a project that names sqlite; it names the member, the capability and the provider")]
    public async Task Sqlite_is_refused_at_build_time()
    {
        var found = await RunAsync("sqlite");

        Assert.Equal(4, found.Count);
        Assert.All(found, d => Assert.Equal(DiagnosticSeverity.Error, d.Severity));
        Assert.All(found, d => Assert.Contains("ObjectComment", d.GetMessage(), StringComparison.Ordinal));
        Assert.All(found, d => Assert.Contains("'sqlite'", d.GetMessage(), StringComparison.Ordinal));
        Assert.Equal(2, found.Count(d => d.GetMessage().Contains("MigrationBuilder.SetTableComment", StringComparison.Ordinal)));
        Assert.Equal(2, found.Count(d => d.GetMessage().Contains("MigrationBuilder.SetColumnComment", StringComparison.Ordinal)));
    }

    [Fact(DisplayName = "naming only postgres builds clean, and naming both providers reports each call once, for sqlite only")]
    public async Task Postgres_alone_is_clean_and_both_report_sqlite()
    {
        Assert.Empty(await RunAsync("postgres"));

        var both = await RunAsync("sqlite;postgres");

        Assert.Equal(4, both.Count);
        Assert.All(both, d => Assert.Contains("'sqlite'", d.GetMessage(), StringComparison.Ordinal));
    }

    [Fact(DisplayName = "a project that names no provider is not checked")]
    public async Task No_providers_no_check()
    {
        Assert.Empty(await RunAsync(""));
    }
}
