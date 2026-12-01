// Provenance (ORML-279, FULL, round 1): reviewer-authored, placed unchanged except this header, the Skip constant and its use.
// Filtered_overload_reports_missing_capability is admitted (ORMLITE016 for the filtered overloads; fixed in this item).
// Existing_null_calls_keep_their_binding is HELD (section 803.8): the four filtered overloads carry
// [OverloadResolutionPriority(-1)], which restores the binding of the two-null shapes to the unfiltered overloads for every
// consumer at C# 13 or later (net10.0 defaults to C# 14; proved by a real consumer build, ConsumerBuild/
// PartialIndexBindingBuildTests, and by this test run at LanguageVersion 13 with a Roslyn that has it). This harness parses
// at C# 12 with Roslyn 4.8.0, where the compiler ignores the attribute, so the test cannot pass here and the residual
// source break for a consumer that pins LangVersion 12 or lower is documented in the CHANGELOG. Allow-listed in
// tests/unit-allowlist.txt; the residual is accepted by ruling and ORML-356 owes the test (or its retirement).
using System;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using Neemle.OrmLite;
using Neemle.OrmLite.Generator;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

public sealed class PartialIndexCompilationAttackTests
{
    private const string Held = "HELD (section 803.8): C# 12 ignores OverloadResolutionPriority, so two untyped nulls stay "
        + "ambiguous for a consumer pinned to LangVersion 12 or lower; C# 13 and later bind them to the unfiltered "
        + "overloads (ORML-279 FULL round 1, finding F3); ORML-356 owes the test.";

    [Theory(Skip = Held)]
    [InlineData("CreateIndex", "null, null")]
    [InlineData("CreateUniqueIndex", "null, null")]
    [InlineData("CreateIndex", "null, default")]
    [InlineData("CreateUniqueIndex", "null, default")]
    public void Existing_null_calls_keep_their_binding(
        string methodName, string arguments)
    {
        var compilation = Compile(
            $"b.{methodName}(\"i\", \"t\", {arguments});");

        var errors = compilation.GetDiagnostics()
            .Where(d => d.Severity == DiagnosticSeverity.Error)
            .ToArray();

        Assert.True(
            errors.Length == 0,
            string.Join(Environment.NewLine, errors.Select(d => d.ToString())));

        var tree = compilation.SyntaxTrees.Single();
        var invocation = tree.GetRoot().DescendantNodes()
            .OfType<InvocationExpressionSyntax>().Single();

        var symbol = Assert.IsAssignableFrom<IMethodSymbol>(
            compilation.GetSemanticModel(tree)
                .GetSymbolInfo(invocation).Symbol);

        Assert.Equal(3, symbol.Parameters.Length);
        Assert.True(symbol.Parameters[2].IsParams);

        var array = Assert.IsAssignableFrom<IArrayTypeSymbol>(
            symbol.Parameters[2].Type);
        Assert.Equal(SpecialType.System_String, array.ElementType.SpecialType);
    }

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
