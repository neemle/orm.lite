using System.Collections.Immutable;
using System.Reflection;
using System.Runtime.Loader;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Neemle.OrmLite.Generator;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.Mapping;

// Drives the entity and migration generators over one fixture source (namespace Fixture, `using Neemle.OrmLite`) and
// compiles and loads what it produced into a collectible context. The generator runs in this process, so the coverage
// of this tier sees it.
internal sealed class MappingGenerator
{
    private static int _qaLoads;

    private const string Header = "using System; using Neemle.OrmLite; namespace Fixture;\n";

    private static readonly Lazy<MetadataReference[]> References = new(BuildReferences);

    private static int counter;

    private readonly byte[]? _library;

    private MappingGenerator(ImmutableArray<Diagnostic> diagnostics, string generated, Compilation output, byte[]? library)
    {
        Diagnostics = diagnostics;
        Generated = generated;
        Output = output;
        _library = library;
        _loaded = new Lazy<Assembly>(Emit, LazyThreadSafetyMode.ExecutionAndPublication);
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
        return Run(source, [MetadataReference.CreateFromImage(image.ToArray())], library: image.ToArray());
    }

    // The fixture plus one more file in the global namespace (`using Neemle.OrmLite`, no namespace declaration).
    internal static MappingGenerator WithGlobal(string source, string global) => Run(source, [], global);

    private static MappingGenerator Run(string source, MetadataReference[] extra, string global = "", byte[]? library = null)
    {
        var compilation = CSharpCompilation.Create(
            "MappingFixture" + Interlocked.Increment(ref counter),
            [CSharpSyntaxTree.ParseText(Header + source),
                CSharpSyntaxTree.ParseText("using System; using Neemle.OrmLite;\n" + global)],
            References.Value.Concat(extra),
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary,
                nullableContextOptions: NullableContextOptions.Enable));
        var driver = CSharpGeneratorDriver.Create(
                [new OrmGenerator().AsSourceGenerator(), new MigrationGenerator().AsSourceGenerator(),
                    new Neemle.JsonLite.Generator.JsonLiteGenerator().AsSourceGenerator()],
                optionsProvider: new BuildProperties(JsonLiteRoots))
            .RunGeneratorsAndUpdateCompilation(compilation, out var output, out _);
        var run = driver.GetRunResult();
        var generated = string.Join("\n", run.Results.SelectMany(r => r.GeneratedSources).Select(s => s.SourceText.ToString()));
        return new MappingGenerator(run.Diagnostics, generated, output, library);
    }

    // The package's build assets register the JsonColumn attribute as a JsonLite root; the fixtures run the generators
    // in this process, so the same property is passed here, beside the caller's.
    private static readonly IReadOnlyDictionary<string, string> JsonLiteRoots = new Dictionary<string, string>
    {
        ["JsonLiteRootAttributes"] = "Neemle.OrmLite.JsonColumnAttribute",
    };

    internal Diagnostic Single(string id) => Assert.Single(Diagnostics, d => d.Id == id);

    // The fixture's Scenario.RunAsync(OrmContext) after migrating the fixture's own baseline: the generated API runs as
    // an application would call it, and the lines it returns are what the test compares.
    internal async Task<IReadOnlyList<string>> ScenarioAsync(OrmContext db)
    {
        var assembly = await MigrateAsync(db);
        var run = assembly.GetType("Fixture.Scenario", throwOnError: true)!.GetMethod("RunAsync")!;
        return await (Task<IReadOnlyList<string>>)run.Invoke(null, [db])!;
    }

    // Loads the fixture and migrates its own baseline onto the database.
    internal async Task<Assembly> MigrateAsync(OrmContext db)
    {
        var assembly = Load();
        var contributions = (MigrationContribution[])assembly
            .GetType("Neemle.OrmLite.Generated." + Output.AssemblyName! + "Migrations", throwOnError: true)!
            .GetField("Contributions")!.GetValue(null)!;
        await db.MigrateAsync(contributions);
        return assembly;
    }

    // The Neemle.OrmLite attributes one fixture type (or one of its properties) carries at runtime, read back by reflection.
    internal int Declarations(string type, string? property = null)
    {
        var t = Load().GetType("Fixture." + type, throwOnError: true)!;
        var all = property is null ? t.GetCustomAttributes(false) : t.GetProperty(property)!.GetCustomAttributes(false);
        return all.Count(a => a.GetType().Namespace == "Neemle.OrmLite");
    }

    // One fixture is loaded once, whatever number of providers or reads use it: every load runs the fixture's module
    // constructor, which registers its migrations for the rest of the process, and the migration history that the
    // shared engine database then carries (and that a schema diff recipe lists, with a size limit) grows with each load.
    // The load is guarded by one lazy with execution and publication: test classes run in parallel unless a run caps its
    // threads, and two loads of one fixture would run its module constructor twice (ORML-297, review round 2).
    internal Assembly Load() => _loaded.Value;

    private readonly Lazy<Assembly> _loaded;

    private Assembly Emit()
    {
        if (Interlocked.Increment(ref _qaLoads) > 36) throw new InvalidOperationException("QA LOADCOUNT EXCEEDED 36");
        Assert.Empty(Diagnostics);
        using var stream = new MemoryStream();
        var emitted = Output.Emit(stream);
        Assert.True(emitted.Success, string.Join("\n", emitted.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error)));
        stream.Position = 0;
        var context = new AssemblyLoadContext(null, isCollectible: true);
        if (_library is not null) context.LoadFromStream(new MemoryStream(_library));
        var assembly = context.LoadFromStream(stream);
        System.Runtime.CompilerServices.RuntimeHelpers.RunModuleConstructor(assembly.ManifestModule.ModuleHandle);
        return assembly;
    }

    private static MetadataReference[] BuildReferences()
    {
        _ = typeof(OrmContext);
        _ = typeof(Neemle.JsonLite.JsonCodec);
        var platform = (AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") as string ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);
        return AppDomain.CurrentDomain.GetAssemblies()
            .Where(a => !a.IsDynamic && !string.IsNullOrEmpty(a.Location)).Select(a => a.Location)
            .Concat(platform).Distinct(StringComparer.Ordinal)
            .Select(path => (MetadataReference)MetadataReference.CreateFromFile(path)).ToArray();
    }
}

// The build properties of one fixture run, as the compiler hands an analyzer a consumer's CompilerVisibleProperty values.
internal sealed class BuildProperties(IReadOnlyDictionary<string, string> properties) : AnalyzerConfigOptionsProvider
{
    public override AnalyzerConfigOptions GlobalOptions { get; } = new Options(properties);

    public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => GlobalOptions;

    public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => GlobalOptions;

    private sealed class Options(IReadOnlyDictionary<string, string> properties) : AnalyzerConfigOptions
    {
        public override bool TryGetValue(string key, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out string? value)
        {
            const string Prefix = "build_property.";
            value = null;
            return key.StartsWith(Prefix, StringComparison.Ordinal)
                && properties.TryGetValue(key[Prefix.Length..], out value);
        }
    }
}
