using System.Collections.Immutable;
using System.Reflection;
using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Neemle.OrmLite.Generator;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Mapping;

// Drives the entity and migration generators over one fixture source (namespace Fixture, `using Neemle.OrmLite`) and, when asked,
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

    // The fixture plus one more file in the global namespace (`using Neemle.OrmLite`, no namespace declaration).
    internal static MappingGenerator WithGlobal(string source, string global) => Run(source, [], global);

    private static MappingGenerator Run(string source, MetadataReference[] extra, string global = "")
    {
        var compilation = CSharpCompilation.Create(
            "MappingFixture" + Interlocked.Increment(ref counter),
            [CSharpSyntaxTree.ParseText(Header + source),
                CSharpSyntaxTree.ParseText("using System; using Neemle.OrmLite;\n" + global)],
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

    internal Assembly Load()
    {
        Assert.Empty(Diagnostics);
        using var stream = new MemoryStream();
        var emitted = Output.Emit(stream);
        Assert.True(emitted.Success, string.Join("\n", emitted.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)));
        stream.Position = 0;
        var assembly = new AssemblyLoadContext(null, isCollectible: true).LoadFromStream(stream);
        var registered = OrmMigrationRegistry.Tokens;
        System.Runtime.CompilerServices.RuntimeHelpers.RunModuleConstructor(assembly.ManifestModule.ModuleHandle);
        Unregister(OrmMigrationRegistry.Tokens.Except(registered, StringComparer.Ordinal));
        return assembly;
    }

    // The module constructor of a loaded fixture registers its migrations in the process-wide registry, where they
    // would outlive the fixture and answer every later `MigrateAsync()` of this test assembly (a test that expects the
    // refusal of an empty registry would see them). The registry has no removal, so the fixture's tokens are taken out of
    // its dictionary: no test reads them back, each runs its fixture's contributions explicitly.
    private static void Unregister(IEnumerable<string> tokens)
    {
        var sources = (System.Collections.Concurrent.ConcurrentDictionary<string, Func<IReadOnlyList<MigrationContribution>>>)
            typeof(OrmMigrationRegistry).GetField("Sources", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;
        foreach (var token in tokens) sources.TryRemove(token, out _);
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
