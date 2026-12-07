// Provenance (ORML-279, FULL, round 1): reviewer-authored, placed unchanged except this header; the held theory with its Skip constant is no longer here (see below).
// Filtered_overload_reports_missing_capability is admitted (ORMLITE016 for the filtered overloads; fixed in this item).
// The two-null binding theory (Existing_null_calls_keep_their_binding, ORML-279 FULL round 1, F3) moved to the
// Roslyn 4.14 harness, tests/Unit/Neemle.OrmLite.Tests.Unit.Roslyn14 (ORML-356): it needs a compiler that honours
// [OverloadResolutionPriority] at C# 13, which this project, pinned to Roslyn 4.8.0 on purpose, is not.
using System;
using System.Collections.Immutable;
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

public sealed class PartialIndexCompilationAttackTests
{
    [Theory]
    [InlineData("CreateIndex", false)]
    [InlineData("CreateUniqueIndex", false)]
    [InlineData("CreateIndex", true)]
    [InlineData("CreateUniqueIndex", true)]
    public async Task Filtered_overload_reports_missing_capability(
        string methodName, bool terms)
    {
        var key = terms
            ? "new IndexTerm[] { IndexTerm.Asc(\"email\") }"
            : "new string[] { \"email\" }";

        var compilation = Compile(
            $"b.{methodName}(\"i\", \"t\", {key}, " +
            "IndexCondition.Null(\"deleted_at\"));");

        Assert.Empty(compilation.GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error));

        var options = new AnalyzerOptions(
            ImmutableArray.Create<AdditionalText>(new Manifest()),
            new Configuration());

        var diagnostics = await compilation.WithAnalyzers(
            ImmutableArray.Create<DiagnosticAnalyzer>(
                new CapabilityAnalyzer()),
            options).GetAnalyzerDiagnosticsAsync();

        Assert.Contains(diagnostics, d =>
            d.Id == "ORMLITE016" &&
            d.GetMessage().Contains("PartialIndex", StringComparison.Ordinal));
    }

    private static CSharpCompilation Compile(string body)
    {
        var platform =
            (AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") as string ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);

        var paths = platform
            .Append(typeof(MigrationBuilder).Assembly.Location)
            .Distinct(StringComparer.Ordinal);

        var references = paths
            .Select(p => (MetadataReference)MetadataReference.CreateFromFile(p))
            .ToArray();

        var source =
            "using Neemle.OrmLite;\n" +
            "public static class Consumer {\n" +
            "  public static void Run(MigrationBuilder b) {\n" +
            body + "\n  }\n}\n";

        return CSharpCompilation.Create(
            "PartialIndexConsumer",
            new[]
            {
                CSharpSyntaxTree.ParseText(
                    source, new CSharpParseOptions(LanguageVersion.CSharp12))
            },
            references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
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
        public override bool TryGetValue(string key, out string value)
        {
            value = key == "build_property.OrmLiteProviders" ? "review" : "";
            return key == "build_property.OrmLiteProviders";
        }
    }
}
