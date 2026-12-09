using System.Collections;
using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using Neemle.OrmLite.Generator;

namespace Neemle.OrmLite.Tests.Unit.RowHistory;

internal sealed class HistoryGeneratorRun
{
    internal const string OptionStep = "OrmLiteHistoryOption";

    internal const string ResolvedStep = "OrmLiteResolvedEntities";

    internal const string Property = "build_property.OrmLiteRowHistory";

    private const string Header = "using System; using Neemle.OrmLite; namespace Fixture;\n";

    private static readonly Lazy<MetadataReference[]> References = new(() =>
        (AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") as string ?? "")
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Append(typeof(ViewAttribute).Assembly.Location)
            .Distinct(StringComparer.Ordinal)
            .Select(path => (MetadataReference)MetadataReference.CreateFromFile(path))
            .ToArray());

    private HistoryGeneratorRun(GeneratorDriver driver, Compilation compilation)
    {
        Driver = driver;
        Compilation = compilation;
        var run = driver.GetRunResult();
        Diagnostics = run.Diagnostics;
        Generated = string.Join("\n", run.GeneratedTrees.Select(t => t.ToString()));
    }

    internal GeneratorDriver Driver { get; }

    internal Compilation Compilation { get; }

    internal ImmutableArray<Diagnostic> Diagnostics { get; }

    internal string Generated { get; }

    internal int Count(string id) => Diagnostics.Count(d => d.Id == id);

    internal IEnumerable<string> Ids => Diagnostics.Select(d => d.Id).Where(id => id.StartsWith("ORMLITE", StringComparison.Ordinal));

    internal static string Entity(string history = "", string name = "Doc") =>
        "[Table(\"" + name.ToLowerInvariant() + "s\")] [SoftDelete(Tenant = SoftDeleteAttribute.Platform" + history + ")] public class "
        + name + " { [Key] public Guid Id { get; set; } public string Name { get; set; } = \"\"; public DateTime? DeletedAt { get; set; } }\n";

    internal static string Manifest(params string[] none) =>
        string.Join("\n", Enum.GetValues<Capability>().Select(c => c + "=" + (none.Contains(c.ToString()) ? "None" : "Native"))) + "\n";

    internal static HistoryGeneratorRun Run(string source, string? property = null, string? providers = null,
        params (string Provider, string Text)[] manifests) =>
        Start(source, property, providers, manifests);

    internal static HistoryGeneratorRun Start(string source, string? property, string? providers,
        params (string Provider, string Text)[] manifests)
    {
        var compilation = CSharpCompilation.Create(
            "HistoryFixture", [CSharpSyntaxTree.ParseText(Header + source)], References.Value,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary,
                nullableContextOptions: NullableContextOptions.Enable));
        var driver = CSharpGeneratorDriver.Create(
            [new OrmGenerator().AsSourceGenerator()],
            manifests.Select(m => (AdditionalText)new ManifestText(m.Provider, m.Text)),
            null,
            new Options(property, providers),
            new GeneratorDriverOptions(IncrementalGeneratorOutputKind.None, trackIncrementalGeneratorSteps: true));
        return new HistoryGeneratorRun(driver.RunGenerators(compilation), compilation);
    }

    internal HistoryGeneratorRun Run() => new(Driver.RunGenerators(Compilation), Compilation);

    internal HistoryGeneratorRun WithProperty(string? property, string? providers = null) =>
        new(Driver.WithUpdatedAnalyzerConfigOptions(new Options(property, providers)).RunGenerators(Compilation), Compilation);

    internal IEnumerable<IncrementalStepRunReason> Reasons(string step) =>
        Driver.GetRunResult().Results[0].TrackedSteps[step].SelectMany(s => s.Outputs).Select(o => o.Reason);

    internal IReadOnlyList<(string Mode, bool Explicit, int? Undefined)> Resolved() =>
        Driver.GetRunResult().Results[0].TrackedSteps[ResolvedStep]
            .SelectMany(s => s.Outputs).Select(o => o.Value)
            .SelectMany(batch => ((IEnumerable)batch).Cast<object>())
            .Select(entity => entity.GetType().GetProperty("Soft")!.GetValue(entity))
            .Where(soft => soft is not null)
            .Select(soft => (
                soft!.GetType().GetProperty("Mode")!.GetValue(soft)!.ToString()!,
                (bool)soft.GetType().GetProperty("ModeExplicit")!.GetValue(soft)!,
                (int?)soft.GetType().GetProperty("UndefinedHistory")!.GetValue(soft)))
            .ToList();

    private sealed class ManifestText(string provider, string text) : AdditionalText
    {
        public override string Path { get; } = "/assets/ormlite.capabilities." + provider + ".txt";

        public override SourceText GetText(CancellationToken cancellationToken = default) =>
            SourceText.From(text, Encoding.UTF8);
    }

    private sealed class Options(string? property, string? providers) : AnalyzerConfigOptionsProvider
    {
        private sealed class Bag(string? property, string? providers) : AnalyzerConfigOptions
        {
            public override bool TryGetValue(string key, [NotNullWhen(true)] out string? value)
            {
                value = key switch
                {
                    Property => property,
                    "build_property.OrmLiteProviders" => providers,
                    _ => null,
                };
                return value is not null;
            }
        }

        public override AnalyzerConfigOptions GlobalOptions { get; } = new Bag(property, providers);

        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree) => GlobalOptions;

        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile) => GlobalOptions;
    }
}
