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
        var trees = PinnedSources(root)
            .OrderBy(s => s.Path, StringComparer.Ordinal)
            .Select(s => CSharpSyntaxTree.ParseText(s.Text, parse, s.Path))
            .Append(CSharpSyntaxTree.ParseText(ImplicitUsings, parse, "ImplicitUsings.cs"))
            .ToArray();
        var compilation = CSharpCompilation.Create(
            FixtureAssemblyName,
            trees,
            References,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, nullableContextOptions: NullableContextOptions.Enable));
        var result = CSharpGeneratorDriver
            .Create([new OrmGenerator().AsSourceGenerator()], parseOptions: parse)
            .RunGeneratorsAndUpdateCompilation(compilation, out _, out _)
            .GetRunResult();
        Assert.Empty(result.Diagnostics);
        return result.Results.SelectMany(r => r.GeneratedSources).Select(s => (s.HintName, s.SourceText.ToString())).ToList();
    }

    public static IEnumerable<(string Path, string Text)> PinnedSources(string root) =>
        PinnedFixtureDirectories
            .SelectMany(d => Directory.GetFiles(Path.Combine(root, FixturesDirectory.Replace('/', Path.DirectorySeparatorChar), d), "*.cs", SearchOption.AllDirectories))
            .Select(f => (Path.GetRelativePath(root, f).Replace('\\', '/'), File.ReadAllText(f)));
}
