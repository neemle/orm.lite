using System.Diagnostics.CodeAnalysis;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Neemle.OrmLite.Generator;

namespace Neemle.OrmLite.Tests.Unit;

// Drives the real source generator in process over one fixture source and returns everything it wrote.
internal static class GeneratorRun
{
    private static readonly Lazy<MetadataReference[]> References = new(() =>
        (AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") as string ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Append(typeof(ViewAttribute).Assembly.Location)
            .Distinct(StringComparer.Ordinal)
            .Select(path => (MetadataReference)MetadataReference.CreateFromFile(path))
            .ToArray());

    internal static string Generated(string source) =>
        string.Join("\n", Run(source).GeneratedTrees.Select(t => t.ToString()));

    internal static (IReadOnlyList<(string HintName, string Source)> Documents, IReadOnlyList<string> DiagnosticIds)
        Documents(string source)
    {
        var result = Run(source);
        return (result.Results.SelectMany(r => r.GeneratedSources)
                .Select(s => (s.HintName, s.SourceText.ToString())).ToArray(),
            result.Diagnostics.Select(d => d.Id).Order(StringComparer.Ordinal).ToArray());
    }

    internal static Compilation Compiled(string source)
    {
        Driver().RunGeneratorsAndUpdateCompilation(Input(source), out var output, out _);
        return output;
    }

    private static GeneratorDriverRunResult Run(string source) => Driver().RunGenerators(Input(source)).GetRunResult();

    private static GeneratorDriver Driver() =>
        CSharpGeneratorDriver.Create([new OrmGenerator().AsSourceGenerator()], null, null, new Options());

    private static CSharpCompilation Input(string source) =>
        CSharpCompilation.Create(
            "UnitGeneratorFixture",
            [CSharpSyntaxTree.ParseText("using System; using Neemle.OrmLite; namespace Fixture;\n" + source)],
            References.Value,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary,
                nullableContextOptions: NullableContextOptions.Enable));

    private sealed class Options : AnalyzerConfigOptionsProvider
    {
        private sealed class Global : AnalyzerConfigOptions
        {
            public override bool TryGetValue(string key, [NotNullWhen(true)] out string? value)
            {
                value = key == "build_property.OrmLiteDefaultTenant" ? "ScopeId" : null;
                return value is not null;
            }
        }

        public override AnalyzerConfigOptions GlobalOptions { get; } = new Global();

        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => GlobalOptions;

        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => GlobalOptions;
    }
}
