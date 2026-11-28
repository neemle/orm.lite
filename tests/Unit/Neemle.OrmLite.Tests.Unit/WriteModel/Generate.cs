using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Neemle.OrmLite.Generator;

namespace Neemle.OrmLite.Tests.Unit.WriteModel;

/// <summary>Runs the entity generator over a fixture source in memory and compiles what it wrote.</summary>
internal static class Generate
{
    private const string Header = "using System; using Neemle.OrmLite; namespace Fixture;\n";

    private static readonly Lazy<MetadataReference[]> References = new(() =>
    {
        _ = typeof(OrmContext);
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

    internal static Result Run(string source)
    {
        var compilation = CSharpCompilation.Create("Fixture" + Guid.NewGuid().ToString("N"),
            [CSharpSyntaxTree.ParseText(Header + source)], References.Value,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
        var driver = CSharpGeneratorDriver.Create(new OrmGenerator())
            .RunGeneratorsAndUpdateCompilation(compilation, out var output, out _);
        var run = driver.GetRunResult();
        var text = string.Join("\n", run.Results.SelectMany(r => r.GeneratedSources).Select(s => s.SourceText.ToString()));
        return new Result(run.Diagnostics, text, output.GetDiagnostics());
    }

    /// <summary>The generated text with runs of whitespace collapsed, so a test can look for one member.</summary>
    internal static string Flat(this Result result) =>
        System.Text.RegularExpressions.Regex.Replace(result.Text, @"\s+", " ");
}
