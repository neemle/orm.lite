using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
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
    private static readonly UTF8Encoding StrictUtf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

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

    public static List<(string Name, string Text)> Generate(string root) => Generate(PinnedSources(root).ToList());

    public static List<(string Name, string Text)> Generate(IReadOnlyList<(string Path, string Text)> fixtures)
    {
        var parse = new CSharpParseOptions(LanguageVersion.Latest);
        var compilation = Compile(fixtures, parse);
        var result = CSharpGeneratorDriver
            .Create([new OrmGenerator().AsSourceGenerator()], parseOptions: parse)
            .RunGeneratorsAndUpdateCompilation(compilation, out _, out _)
            .GetRunResult();
        Assert.Empty(result.Diagnostics);
        return result.Results.SelectMany(r => r.GeneratedSources).Select(s => (s.HintName, s.SourceText.ToString())).ToList();
    }

    private static CSharpCompilation Compile(IReadOnlyList<(string Path, string Text)> fixtures, CSharpParseOptions parse) => CSharpCompilation.Create(
        FixtureAssemblyName,
        fixtures
            .OrderBy(s => s.Path, StringComparer.Ordinal)
            .Select(s => CSharpSyntaxTree.ParseText(s.Text, parse, s.Path))
            .Append(CSharpSyntaxTree.ParseText(ImplicitUsings, parse, "ImplicitUsings.cs")),
        References,
        new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary,
            nullableContextOptions: NullableContextOptions.Enable));

    public static string? FixtureRefusal(string root) => ReadFixtures(root).Refusal;

    public static (string? Refusal, IReadOnlyList<(string Path, string Text)> Fixtures) ReadFixtures(string root)
    {
        foreach (var directory in PinnedFixtureDirectories.Select(d => FixturesDirectory + "/" + d + "/"))
            if (!Directory.Exists(Path.Combine(root, directory.Replace('/', Path.DirectorySeparatorChar))))
                return ("no fixture source in " + directory, []);
        var fixtures = PinnedSources(root).ToList();
        foreach (var directory in PinnedFixtureDirectories.Select(d => FixturesDirectory + "/" + d + "/"))
            if (!fixtures.Any(f => f.Path.StartsWith(directory, StringComparison.Ordinal)))
                return ("no fixture source in " + directory, []);
        return (null, fixtures);
    }

    public static string? CaptureRefusal(string root, IReadOnlyCollection<(string Name, string Text)> generated)
    {
        var (refusal, fixtures) = ReadFixtures(root);
        return refusal ?? CaptureRefusal(fixtures, generated);
    }

    public static string? CaptureRefusal(
        IReadOnlyList<(string Path, string Text)> fixtures, IReadOnlyCollection<(string Name, string Text)> generated)
    {
        if (!generated.Any(g => g.Name.StartsWith(EntityOutputPrefix, StringComparison.Ordinal)))
            return "the generator produced no " + EntityOutputPrefix + "*.g.cs source";
        var parse = new CSharpParseOptions(LanguageVersion.Latest);
        var trees = new List<SyntaxTree>();
        foreach (var (name, text) in generated)
        {
            if (!IsFlatHintName(name)) return name + " is not a flat .g.cs hint name";
            if (string.IsNullOrWhiteSpace(text)) return name + " is empty";
            if (!SurvivesUtf8(text)) return name + " does not survive a strict UTF-8 round trip";
            var tree = CSharpSyntaxTree.ParseText(text, parse, name);
            var error = tree.GetDiagnostics().FirstOrDefault(d => d.Severity == DiagnosticSeverity.Error);
            if (error is not null) return name + " does not parse as C#: " + error;
            if (name.StartsWith(EntityOutputPrefix, StringComparison.Ordinal)
                && !tree.GetRoot().DescendantNodes().OfType<BaseTypeDeclarationSyntax>().Any())
                return name + " declares no type";
            trees.Add(tree);
        }
        using var stream = new MemoryStream();
        var emitted = Compile(fixtures, parse).AddSyntaxTrees(trees).Emit(stream);
        return emitted.Success
            ? null
            : "the generated sources do not emit with the fixtures: "
              + emitted.Diagnostics.FirstOrDefault(d => d.Severity == DiagnosticSeverity.Error);
    }

    private static bool IsFlatHintName(string name) =>
        name.EndsWith(".g.cs", StringComparison.Ordinal)
        && name.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-');

    private static bool SurvivesUtf8(string text)
    {
        try
        {
            return string.Equals(StrictUtf8.GetString(StrictUtf8.GetBytes(text)), text, StringComparison.Ordinal);
        }
        catch (EncoderFallbackException)
        {
            return false;
        }
    }

    public static IEnumerable<(string Path, string Text)> PinnedSources(string root) =>
        PinnedFixtureDirectories
            .SelectMany(d => Directory.GetFiles(Path.Combine(root, FixturesDirectory.Replace('/', Path.DirectorySeparatorChar), d), "*.cs", SearchOption.AllDirectories))
            .Select(f => (Path.GetRelativePath(root, f).Replace('\\', '/'), File.ReadAllText(f)));
}
