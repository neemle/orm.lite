using System.Collections.Immutable;
using System.Reflection;
using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Neemle.OrmLite.Generator;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.Mapping;

// Drives the entity and migration generators over one fixture source (namespace Fixture, `using Neemle.OrmLite`) and
// compiles and loads what it produced into a collectible context. The generator runs in this process, so the coverage
// of this tier sees it.
internal sealed class MappingGenerator
{
    private const string Header = "using System; using Neemle.OrmLite; namespace Fixture;\n";

    private static readonly Lazy<MetadataReference[]> References = new(BuildReferences);

    private static int counter;

    private MappingGenerator(ImmutableArray<Diagnostic> diagnostics, string generated, Compilation output)
    {
        Diagnostics = diagnostics;
        Generated = generated;
        Output = output;
    }

    internal ImmutableArray<Diagnostic> Diagnostics { get; }

    internal string Generated { get; }

    internal Compilation Output { get; }

    internal IEnumerable<string> Ids => Diagnostics.Select(d => d.Id);

    internal static MappingGenerator Run(string source) => Run(source, []);

    // The fixture compiled against one more assembly, built from `library` (namespace Library, no ORM reference used):
    // a model the fixture maps from outside its own assembly.
    internal static MappingGenerator Run(string source, string library)
    {
        var compiled = CSharpCompilation.Create(
            "MappingLibrary" + Interlocked.Increment(ref counter),
            [CSharpSyntaxTree.ParseText("using System; namespace Library;\n" + library)],
            References.Value,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var image = new MemoryStream();
        Assert.True(compiled.Emit(image).Success);
        return Run(source, [MetadataReference.CreateFromImage(image.ToArray())]);
    }

    private static MappingGenerator Run(string source, MetadataReference[] extra)
    {
        var compilation = CSharpCompilation.Create(
            "MappingFixture" + Interlocked.Increment(ref counter),
            [CSharpSyntaxTree.ParseText(Header + source)],
            References.Value.Concat(extra),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary,
                nullableContextOptions: NullableContextOptions.Enable));
        var driver = CSharpGeneratorDriver.Create(new OrmGenerator(), new MigrationGenerator())
            .RunGeneratorsAndUpdateCompilation(compilation, out var output, out _);
        var run = driver.GetRunResult();
        var generated = string.Join("\n", run.Results.SelectMany(r => r.GeneratedSources).Select(s => s.SourceText.ToString()));
        return new MappingGenerator(run.Diagnostics, generated, output);
    }

    internal Diagnostic Single(string id) => Assert.Single(Diagnostics, d => d.Id == id);

    // The fixture's Scenario.RunAsync(OrmContext) after migrating the fixture's own baseline: the generated API runs as
    // an application would call it, and the lines it returns are what the test compares.
    internal async Task<IReadOnlyList<string>> ScenarioAsync(OrmContext db)
    {
        var assembly = Load();
        var token = Output.AssemblyName!;
        var contributions = (MigrationContribution[])assembly
            .GetType("Neemle.OrmLite.Generated." + token + "Migrations", throwOnError: true)!
            .GetField("Contributions")!.GetValue(null)!;
        await db.MigrateAsync(contributions);
        var run = assembly.GetType("Fixture.Scenario", throwOnError: true)!.GetMethod("RunAsync")!;
        return await (Task<IReadOnlyList<string>>)run.Invoke(null, [db])!;
    }

    // The Neemle.OrmLite attributes one fixture type (or one of its properties) carries at runtime, read back by reflection.
    internal int Declarations(string type, string? property = null)
    {
        var t = Load().GetType("Fixture." + type, throwOnError: true)!;
        var all = property is null ? t.GetCustomAttributes(false) : t.GetProperty(property)!.GetCustomAttributes(false);
        return all.Count(a => a.GetType().Namespace == "Neemle.OrmLite");
    }

    internal Assembly Load()
    {
        Assert.Empty(Diagnostics);
        using var stream = new MemoryStream();
        var emitted = Output.Emit(stream);
        Assert.True(emitted.Success, string.Join("\n", emitted.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)));
        stream.Position = 0;
        var assembly = new AssemblyLoadContext(null, isCollectible: true).LoadFromStream(stream);
        System.Runtime.CompilerServices.RuntimeHelpers.RunModuleConstructor(assembly.ManifestModule.ModuleHandle);
        return assembly;
    }

    private static MetadataReference[] BuildReferences()
    {
        _ = typeof(OrmContext);
        var platform = (AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") as string ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);
        return AppDomain.CurrentDomain.GetAssemblies()
            .Where(a => !a.IsDynamic && !string.IsNullOrEmpty(a.Location)).Select(a => a.Location)
            .Concat(platform).Distinct(StringComparer.Ordinal)
            .Select(path => (MetadataReference)MetadataReference.CreateFromFile(path)).ToArray();
    }
}
