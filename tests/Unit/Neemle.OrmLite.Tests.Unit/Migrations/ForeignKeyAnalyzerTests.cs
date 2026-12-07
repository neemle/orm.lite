using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using Neemle.OrmLite.Generator;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// ORML-278 on the Unit tier, re-pinned by ORML-379: ORMLITE016 names the member that was written (AddForeignKey,
// AddForeignKeyWithActions or AddCompositeForeignKey) for a project that builds for a provider without AlterConstraint,
// and stays silent for a provider that holds it. BuilderCapabilities keys each member by its own full name (one key per
// member, BuilderCapabilities.cs), so a member missing from that table is silent: this class and ForeignKeyFamilyMatrixTests
// are what turns red then.
public sealed class ForeignKeyAnalyzerTests
{
    private const string Calls = """
        string[] columns = { "a", "b" };
        b.AddForeignKey("fk", "t", "a", "o", "id");
        b.AddForeignKeyWithActions("fk", "t", "a", "o", "id", ReferentialAction.Cascade, ReferentialAction.SetNull);
        b.AddCompositeForeignKey("fk", "t", columns, "o", columns, ReferentialAction.Cascade);
        """;

    [Fact(DisplayName = "each of the three members is one ORMLITE016 that names the member it was written as, AlterConstraint and the provider")]
    public async Task Each_member_is_refused_once()
    {
        var found = await Findings(Calls, "AlterConstraint=None\n");

        Assert.Equal(3, found.Count);
        foreach (var member in new[] { "AddForeignKey", "AddForeignKeyWithActions", "AddCompositeForeignKey" })
            Assert.Single(found, m => m.Contains("'MigrationBuilder." + member + "'", StringComparison.Ordinal));
        Assert.All(found, m => Assert.Contains("AlterConstraint", m, StringComparison.Ordinal));
        Assert.All(found, m => Assert.Contains("provider 'review'", m, StringComparison.Ordinal));
    }

    [Fact(DisplayName = "a provider that holds AlterConstraint is not refused for any of the three members")]
    public async Task A_capable_provider_is_not_refused() =>
        Assert.Empty(await Findings(Calls, "AlterConstraint=Native\n"));

    private static async Task<List<string>> Findings(string body, string manifest)
    {
        var platform = ((string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);
        var references = platform.Append(typeof(MigrationBuilder).Assembly.Location).Distinct(StringComparer.Ordinal)
            .Select(p => (MetadataReference)MetadataReference.CreateFromFile(p)).ToArray();
        var source = "using Neemle.OrmLite;\nusing Neemle.OrmLite.Nodes;\npublic static class Consumer {\n  public static void Run(MigrationBuilder b) {\n"
            + body + "\n  }\n}\n";
        var compilation = CSharpCompilation.Create(
            "ForeignKeyCapabilityConsumer",
            [CSharpSyntaxTree.ParseText(source, new CSharpParseOptions(LanguageVersion.CSharp12))],
            references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        Assert.Empty(compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));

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
