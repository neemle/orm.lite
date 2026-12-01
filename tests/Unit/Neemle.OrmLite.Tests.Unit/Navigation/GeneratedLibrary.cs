using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Neemle.OrmLite.Generator;

namespace Neemle.OrmLite.Tests.Unit.Navigation;

/// <summary>
/// A model library compiled the way a package consumer builds one: the entity generator runs over it, so the library
/// carries the repositories of its entities (a library compiled without the generator has no LibItemOrm to call).
/// </summary>
internal static class GeneratedLibrary
{
    private static readonly Lazy<MetadataReference[]> References = new(() =>
    {
        _ = typeof(OrmContext);
        var platform = (AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") as string ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);
        return AppDomain.CurrentDomain.GetAssemblies()
            .Where(a => !a.IsDynamic && !string.IsNullOrEmpty(a.Location)).Select(a => a.Location)
            .Concat(platform).Distinct(StringComparer.Ordinal)
            .Select(path => (MetadataReference)MetadataReference.CreateFromFile(path)).ToArray();
    });

    /// <summary>The source (namespace Library, `using Neemle.OrmLite`) built with its generated code, as an image reference.</summary>
    internal static MetadataReference Of(string source)
    {
        var compilation = CSharpCompilation.Create("GeneratedLibrary" + Guid.NewGuid().ToString("N"),
            [CSharpSyntaxTree.ParseText("using System; using Neemle.OrmLite; namespace Library;\n" + source)], References.Value,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
        var driver = CSharpGeneratorDriver.Create([new OrmGenerator().AsSourceGenerator()])
            .RunGeneratorsAndUpdateCompilation(compilation, out var output, out _);
        Assert.Empty(driver.GetRunResult().Diagnostics);
        using var image = new MemoryStream();
        var emitted = output.Emit(image);
        Assert.True(emitted.Success, string.Join("\n", emitted.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)));
        return MetadataReference.CreateFromImage(image.ToArray());
    }
}
