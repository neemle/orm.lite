using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using Neemle.OrmLite.Generator;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// ORML-279 on the Unit tier: ORMLITE016 for the filtered CreateIndex and CreateUniqueIndex overloads (BuilderCapabilities).
// The overloads without a filter need nothing, and a provider that holds PartialIndex is not refused. The case that the
// filtered overloads ARE refused for a provider without PartialIndex is PartialIndexCompilationAttackTests.
public sealed class PartialIndexCapabilityDiagnosticTests
{
    private const string Plain = """
        string[] columns = { "a" };
        IndexTerm[] terms = { IndexTerm.Asc("a") };
        b.CreateIndex("i", "t", "a");
        b.CreateUniqueIndex("i", "t", "a", "b");
        b.CreateIndex("i", "t", columns);
        b.CreateUniqueIndex("i", "t", terms);
        b.CreateIndex("i", "t", IndexTerm.Asc("a"));
        """;

    private const string Filtered = """
        string[] columns = { "a" };
        IndexTerm[] terms = { IndexTerm.Asc("a") };
        b.CreateIndex("i", "t", columns, IndexCondition.Null("d"));
        b.CreateUniqueIndex("i", "t", columns, IndexCondition.Null("d"), IndexCondition.NotNull("e"));
        b.CreateIndex("i", "t", terms, IndexCondition.Null("d"));
        b.CreateUniqueIndex("i", "t", terms, IndexCondition.Null("d"));
        """;

    [Fact(DisplayName = "the overloads without a filter raise no ORMLITE016 for a provider without PartialIndex")]
    public async Task Unfiltered_overloads_need_no_capability()
    {
        Assert.Empty(await Findings(Plain, "PartialIndex=None\n"));
    }

    [Fact(DisplayName = "a provider that holds PartialIndex is not refused for the filtered overloads")]
    public async Task A_capable_provider_is_not_refused()
    {
        Assert.Empty(await Findings(Filtered, "PartialIndex=Native\n"));
    }

    [Fact(DisplayName = "each filtered overload call is one ORMLITE016 that names the member, the capability and the provider")]
    public async Task Each_filtered_call_is_refused_once()
    {
        var found = await Findings(Filtered, "PartialIndex=None\n");

        Assert.Equal(4, found.Count);
        Assert.Equal(2, found.Count(m => m.Contains("'MigrationBuilder.CreateIndex'", StringComparison.Ordinal)));
        Assert.Equal(2, found.Count(m => m.Contains("'MigrationBuilder.CreateUniqueIndex'", StringComparison.Ordinal)));
        Assert.All(found, m => Assert.Contains("PartialIndex", m, StringComparison.Ordinal));
        Assert.All(found, m => Assert.Contains("provider 'review'", m, StringComparison.Ordinal));
    }

    [Fact(DisplayName = "AddColumn still names the capability of its column type, and the filtered-index check leaves a plain column type alone")]
    public async Task Add_column_keeps_its_column_type_capability()
    {
        var found = Assert.Single(await Findings("b.AddColumn(\"t\", \"c\", Neemle.OrmLite.Nodes.ColumnType.Decimal);", "ExactDecimal=None\n"));

        Assert.Contains("'MigrationBuilder.AddColumn'", found, StringComparison.Ordinal);
        Assert.Contains("ExactDecimal", found, StringComparison.Ordinal);
        Assert.Empty(await Findings("b.AddColumn(\"t\", \"c\", Neemle.OrmLite.Nodes.ColumnType.Text);", "ExactDecimal=None\nPartialIndex=None\n"));
    }

    private static async Task<List<string>> Findings(string body, string manifest)
    {
        var platform = ((string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);
        var references = platform.Append(typeof(MigrationBuilder).Assembly.Location).Distinct(StringComparer.Ordinal)
            .Select(p => (MetadataReference)MetadataReference.CreateFromFile(p)).ToArray();
        var source = "using Neemle.OrmLite;\npublic static class Consumer {\n  public static void Run(MigrationBuilder b) {\n"
            + body + "\n  }\n}\n";
        var compilation = CSharpCompilation.Create(
            "PartialIndexCapabilityConsumer",
            [CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.CSharp12))],
            references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        var options = new AnalyzerOptions([new Manifest(manifest)], new Configuration());
        var diagnostics = await compilation
            .WithAnalyzers([new CapabilityAnalyzer()], options)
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
