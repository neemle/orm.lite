using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Neemle.OrmLite.Generator;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.OrmLiteGolden;

public static class GoldenSources
{
    public const string GoldenDirectory = "tests/Unit/Neemle.OrmLite.Tests.Unit/OrmLiteGolden/Expected";
    public const string GoldenSuffix = ".golden";
    private const string FixturesDirectory = "tests/Unit/Neemle.OrmLite.Tests.Unit/OrmLiteGolden/Fixtures";
    private const string FixtureAssemblyName = "OrmLite.GoldenFixtures";
    private const string EntityOutputPrefix = "OrmLite.Entities.";
    private static readonly string[] PinnedFixtureDirectories = { "Core", "Golden" };

    private const string ImplicitUsings =
        "global using System; global using System.Collections.Generic; global using System.IO; "
        + "global using System.Linq; global using System.Net.Http; global using System.Threading; "
        + "global using System.Threading.Tasks;";

    private static readonly MetadataReference[] References =
    [
        .. (AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES") as string ?? "")
            .Split(Path.PathSeparator)
            .Where(p => p.Length > 0 && Path.GetFileNameWithoutExtension(p) != typeof(GoldenSources).Assembly.GetName().Name)
            .Select(p => (MetadataReference)MetadataReference.CreateFromFile(p))
    ];

    public static List<(string Name, string Text)> Generate(string root)
    {
        var parse = new CSharpParseOptions(LanguageVersion.Latest);
        var compilation = Compile(root, parse);
        var result = CSharpGeneratorDriver
            .Create([new OrmGenerator().AsSourceGenerator()], parseOptions: parse)
            .RunGeneratorsAndUpdateCompilation(compilation, out _, out _)
            .GetRunResult();
        Assert.Empty(result.Diagnostics);
        return result.Results.SelectMany(r => r.GeneratedSources).Select(s => (s.HintName, s.SourceText.ToString())).ToList();
    }

    private static CSharpCompilation Compile(string root, CSharpParseOptions parse) => CSharpCompilation.Create(
        FixtureAssemblyName,
        PinnedSources(root)
            .OrderBy(s => s.Path, StringComparer.Ordinal)
            .Select(s => CSharpSyntaxTree.ParseText(s.Text, parse, s.Path))
            .Append(CSharpSyntaxTree.ParseText(ImplicitUsings, parse, "ImplicitUsings.cs")),
        References,
        new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary,
            nullableContextOptions: NullableContextOptions.Enable));

    // Why a capture must leave the pins alone, or null. A pinned fixture directory without a source, a generation
    // without entity output, or an output that is empty, does not parse or does not compile with the fixtures would
    // delete or overwrite goldens from a broken run.
    public static string? CaptureRefusal(string root, IReadOnlyCollection<(string Name, string Text)> generated)
    {
        var sources = PinnedSources(root).Select(s => s.Path).ToList();
        foreach (var directory in PinnedFixtureDirectories.Select(d => FixturesDirectory + "/" + d + "/"))
            if (!sources.Any(p => p.StartsWith(directory, StringComparison.Ordinal)))
                return "no fixture source in " + directory;
        if (!generated.Any(g => g.Name.StartsWith(EntityOutputPrefix, StringComparison.Ordinal)))
            return "the generator produced no " + EntityOutputPrefix + "*.g.cs source";
        var parse = new CSharpParseOptions(LanguageVersion.Latest);
        var trees = new List<SyntaxTree>();
        foreach (var (name, text) in generated)
        {
            if (string.IsNullOrWhiteSpace(text)) return name + " is empty";
            var tree = CSharpSyntaxTree.ParseText(text, parse, name);
            var error = tree.GetDiagnostics().FirstOrDefault(d => d.Severity == DiagnosticSeverity.Error);
            if (error is not null) return name + " does not parse as C#: " + error;
            trees.Add(tree);
        }
        var broken = Compile(root, parse).AddSyntaxTrees(trees).GetDiagnostics()
            .FirstOrDefault(d => d.Severity == DiagnosticSeverity.Error);
        return broken is null ? null : "the generated sources do not compile with the fixtures: " + broken;
    }

    public static IEnumerable<(string Path, string Text)> PinnedSources(string root) =>
        PinnedFixtureDirectories
            .SelectMany(d => Directory.GetFiles(Path.Combine(root, FixturesDirectory.Replace('/', Path.DirectorySeparatorChar), d), "*.cs", SearchOption.AllDirectories))
            .Select(f => (Path.GetRelativePath(root, f).Replace('\\', '/'), File.ReadAllText(f)));
}
