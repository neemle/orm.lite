using Xunit;

namespace Neemle.OrmLite.Tests.Unit.OrmLiteGolden;

public class OrmLiteGoldenTests
{
    private const string RegenerateCommand = "dotnet run scripts/GoldenCapture.cs";

    [Fact]
    public void The_generated_source_of_the_non_soft_fixture_entities_is_the_same_code_as_the_golden()
    {
        var root = RuntimeSources.LibraryRoot();
        var golden = Path.Combine(root, GoldenSources.GoldenDirectory.Replace('/', Path.DirectorySeparatorChar));
        var actual = GoldenSources.Generate(root);

        var problems = new List<string>();
        var expectedNames = Directory.Exists(golden)
            ? Directory.GetFiles(golden, "*" + GoldenSources.GoldenSuffix).Select(f => Path.GetFileName(f)[..^GoldenSources.GoldenSuffix.Length]).ToList()
            : new List<string>();
        foreach (var (name, text) in actual)
        {
            var path = Path.Combine(golden, name + GoldenSources.GoldenSuffix);
            if (!File.Exists(path)) { problems.Add($"{name}: generated but has no golden file"); continue; }
            var difference = GeneratedCodeEquivalence.Difference(File.ReadAllText(path), text);
            if (difference is not null) problems.Add($"{name}: {difference}");
        }
        foreach (var name in expectedNames.Where(n => actual.All(a => a.Name != n)))
            problems.Add($"{name}: pinned but no longer generated");

        Assert.True(problems.Count == 0,
            "the generated source of the non-soft fixture entities is no longer the same code as " + GoldenSources.GoldenDirectory + ":\n  "
            + string.Join("\n  ", problems)
            + "\nIf the generator change is intended, regenerate with `" + RegenerateCommand + "`, review the diff of "
            + GoldenSources.GoldenDirectory + " and commit it with the generator change.");
    }

    [Fact]
    public void The_pinned_fixture_directories_hold_no_soft_delete_entity()
    {
        var root = RuntimeSources.LibraryRoot();
        var soft = GoldenSources.PinnedSources(root).Where(s => s.Text.Contains("SoftDelete", StringComparison.Ordinal)).Select(s => s.Path).ToList();
        Assert.True(soft.Count == 0, "the golden pins non-soft entities only; these carry [SoftDelete]: " + string.Join(", ", soft));
    }
}
