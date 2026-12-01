using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Neemle.OrmLite.Generator;

namespace Neemle.OrmLite.Tests.Unit.WriteModel;

/// <summary>Runs the entity generator over a fixture source in memory and compiles what it wrote.</summary>
internal static class Generate
{
    private const string Header = "using System; using Neemle.OrmLite; namespace Fixture;\n";

    private static readonly Lazy<MetadataReference[]> References = new(() =>
    {
        _ = typeof(OrmContext);
        _ = typeof(Neemle.JsonLite.JsonCodec);
        var platform = (AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") as string ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);
        return AppDomain.CurrentDomain.GetAssemblies()
            .Where(a => !a.IsDynamic && !string.IsNullOrEmpty(a.Location)).Select(a => a.Location)
            .Concat(platform).Distinct(StringComparer.Ordinal)
            .Select(p => (MetadataReference)MetadataReference.CreateFromFile(p)).ToArray();
    });

    internal sealed record Result(ImmutableArray<Diagnostic> Diagnostics, string Text, ImmutableArray<Diagnostic> Compile)
    {
        internal IEnumerable<string> Ids => Diagnostics.Select(d => d.Id);

        internal Diagnostic Single(string id) => Assert.Single(Diagnostics, d => d.Id == id);

        internal IEnumerable<Diagnostic> CompileErrors => Compile.Where(d => d.Severity == DiagnosticSeverity.Error);
    }

    /// <summary>A library of entity types compiled without the generator, to reference from a fixture.</summary>
    internal static MetadataReference Library(string source) =>
        CSharpCompilation.Create("Library" + Guid.NewGuid().ToString("N"),
            [CSharpSyntaxTree.ParseText("using System; using Neemle.OrmLite; namespace Library;\n" + source)], References.Value,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary)).ToMetadataReference();

    internal static Result Run(string source, params MetadataReference[] libraries) => Run(source, BuildProperties.None, libraries);

    /// <summary>The generator run with the given build properties (build_property.* keys).</summary>
    internal static Result Run(string source, BuildProperties options, params MetadataReference[] libraries) =>
        Run(source, options, [], libraries);

    /// <summary>The generator run with build properties and additional files, such as provider capability manifests.</summary>
    internal static Result Run(string source, BuildProperties options, AdditionalText[] texts, params MetadataReference[] libraries)
    {
        var compilation = CSharpCompilation.Create("Fixture" + Guid.NewGuid().ToString("N"),
            [CSharpSyntaxTree.ParseText(Header + source)], [.. References.Value, .. libraries],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
        var driver = CSharpGeneratorDriver.Create([new OrmGenerator().AsSourceGenerator()], texts, optionsProvider: options)
            .RunGeneratorsAndUpdateCompilation(compilation, out var output, out _);
        var run = driver.GetRunResult();
        var text = string.Join("\n", run.Results.SelectMany(r => r.GeneratedSources).Select(s => s.SourceText.ToString()));
        return new Result(run.Diagnostics, text, output.GetDiagnostics());
    }

    /// <summary>The diagnostics of one analyzer over a fixture source (no generator run).</summary>
    internal static ImmutableArray<Diagnostic> Analyze(DiagnosticAnalyzer analyzer, string source)
    {
        var compilation = CSharpCompilation.Create("Fixture" + Guid.NewGuid().ToString("N"),
            [CSharpSyntaxTree.ParseText(Header + source)], References.Value,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
        Assert.Empty(compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
        return compilation.WithAnalyzers([analyzer]).GetAnalyzerDiagnosticsAsync().GetAwaiter().GetResult();
    }

    /// <summary>The generated text with runs of whitespace collapsed, so a test can look for one member.</summary>
    internal static string Flat(this Result result) =>
        System.Text.RegularExpressions.Regex.Replace(result.Text, @"\s+", " ");
}

/// <summary>Build properties for an in-memory generator run, as the compiler passes them from MSBuild.</summary>
internal sealed class BuildProperties(Dictionary<string, string> values) : AnalyzerConfigOptionsProvider
{
    internal static readonly BuildProperties None = new([]);

    private sealed class Global(Dictionary<string, string> values) : AnalyzerConfigOptions
    {
        public override bool TryGetValue(string key, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out string? value) =>
            values.TryGetValue(key, out value);
    }

    public override AnalyzerConfigOptions GlobalOptions { get; } = new Global(values);

    internal static BuildProperties Of(string key, string value) => Of((key, value));

    internal static BuildProperties Of(params (string Key, string Value)[] pairs) =>
        new(pairs.ToDictionary(p => "build_property." + p.Key, p => p.Value));

    public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => GlobalOptions;

    public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => GlobalOptions;
}
