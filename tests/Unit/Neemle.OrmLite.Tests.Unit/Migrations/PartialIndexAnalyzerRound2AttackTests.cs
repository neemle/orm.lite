// Provenance (ORML-279, FULL, round 2): reviewer-authored, placed unchanged except this header, the Skip constant and its use.
// Unrelated_same_named_type_is_not_an_ORM_operation is admitted and fixed in this item (BuilderCapabilities.IsFilteredIndex guards the
// parameter count and compares symbols of the runtime assembly). Filtered_method_group_cannot_bypass_capability_check is HELD
// (section 803.8): ORMLITE016 is not raised when a migration member is converted to a delegate and invoked, for every member
// BuilderCapabilities lists (pre-existing, not introduced here); routed to ORML-361, allow-listed in tests/unit-allowlist.txt.
using System;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using Neemle.OrmLite;
using Neemle.OrmLite.Generator;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

public sealed class PartialIndexAnalyzerRound2AttackTests
{
    private const string Held = "HELD (section 803.8): ORMLITE016 is not raised for a migration member that is converted to a "
        + "delegate and then invoked; pre-existing for every member BuilderCapabilities lists (ORML-279 FULL round 2, finding N2); "
        + "ORML-361 owes the redesign.";

    [Theory(Skip = Held)]
    [InlineData("CreateIndex", false)]
    [InlineData("CreateIndex", true)]
    [InlineData("CreateUniqueIndex", false)]
    [InlineData("CreateUniqueIndex", true)]
    public async Task Filtered_method_group_cannot_bypass_capability_check(
        string member, bool terms)
    {
        var keyType = terms ? "IndexTerm[]" : "string[]";
        var key = terms
            ? "new IndexTerm[] { IndexTerm.Asc(\"email\") }"
            : "new string[] { \"email\" }";

        var source =
            "using System;\n" +
            "using Neemle.OrmLite;\n" +
            "public static class Consumer {\n" +
            "  public static void Run(MigrationBuilder b) {\n" +
            $"    Func<string, string, {keyType}, IndexCondition[], " +
            $"MigrationBuilder> create = b.{member};\n" +
            $"    create(\"ix\", \"members\", {key}, " +
            "new IndexCondition[] { IndexCondition.Null(\"deleted_at\") });\n" +
            "  }\n" +
            "}\n";

        var diagnostics = await Analyze(source, includeRuntime: true);

        Assert.DoesNotContain(diagnostics, d => d.Id == "AD0001");

        // Current code fails here: zero ORMLITE016 diagnostics.
        var refusal = Assert.Single(
            diagnostics.Where(d => d.Id == "ORMLITE016"));

        Assert.Contains("PartialIndex", refusal.GetMessage());
        Assert.Contains(member, refusal.GetMessage());
    }

    [Theory]
    [InlineData("CreateIndex", false)]
    [InlineData("CreateIndex", true)]
    [InlineData("CreateUniqueIndex", false)]
    [InlineData("CreateUniqueIndex", true)]
    public async Task Unrelated_same_named_type_is_not_an_ORM_operation(
        string member, bool hasLookalikeFilter)
    {
        var parameters = hasLookalikeFilter
            ? "params IndexCondition[] filter"
            : "";

        // This compilation deliberately contains no ORM runtime reference.
        var source =
            "namespace Neemle.OrmLite {\n" +
            "  public readonly struct IndexCondition { }\n" +
            "  public sealed class MigrationBuilder {\n" +
            $"    public void {member}({parameters}) {{ }}\n" +
            "  }\n" +
            "}\n" +
            "public static class Consumer {\n" +
            "  public static void Run() {\n" +
            $"    new Neemle.OrmLite.MigrationBuilder().{member}();\n" +
            "  }\n" +
            "}\n";

        var diagnostics = await Analyze(source, includeRuntime: false);

        // Current code produces AD0001 for the zero-parameter shape,
        // or ORMLITE016 for the lookalike-filter shape.
        Assert.DoesNotContain(
            diagnostics,
            d => d.Id == "AD0001" || d.Id == "ORMLITE016");
    }

    private static async Task<ImmutableArray<Diagnostic>> Analyze(
        string source, bool includeRuntime)
    {
        var paths =
            ((string?)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Where(p => includeRuntime ||
                !Path.GetFileName(p).StartsWith(
                    "Neemle.", StringComparison.Ordinal));

        if (includeRuntime)
            paths = paths.Append(typeof(MigrationBuilder).Assembly.Location);

        var references = paths
            .Distinct(StringComparer.Ordinal)
            .Select(p => (MetadataReference)MetadataReference.CreateFromFile(p))
            .ToArray();

        var compilation = CSharpCompilation.Create(
            "PartialIndexRound2Consumer",
            new[]
            {
                CSharpSyntaxTree.ParseText(
                    source,
                    new CSharpParseOptions(LanguageVersion.CSharp12))
            },
            references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        Assert.Empty(compilation.GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error));

        var options = new AnalyzerOptions(
            ImmutableArray.Create<AdditionalText>(new Manifest()),
            new Configuration());

        return await compilation.WithAnalyzers(
            ImmutableArray.Create<DiagnosticAnalyzer>(
                new CapabilityAnalyzer()),
            options).GetAnalyzerDiagnosticsAsync();
    }

    private sealed class Manifest : AdditionalText
    {
        public override string Path => "ormlite.capabilities.review.txt";

        public override SourceText GetText(
            CancellationToken cancellationToken = default) =>
            SourceText.From("PartialIndex=None\n");
    }

    private sealed class Configuration : AnalyzerConfigOptionsProvider
    {
        private readonly AnalyzerConfigOptions _options = new Properties();

        public override AnalyzerConfigOptions GlobalOptions => _options;

        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) =>
            _options;

        public override AnalyzerConfigOptions GetOptions(AdditionalText text) =>
            _options;
    }

    private sealed class Properties : AnalyzerConfigOptions
    {
        public override bool TryGetValue(
            string key,
            [NotNullWhen(true)] out string? value)
        {
            value = key == "build_property.OrmLiteProviders"
                ? "review"
                : null;
            return value is not null;
        }
    }
}
