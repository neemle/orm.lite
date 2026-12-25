using Xunit;

namespace Neemle.OrmLite.Tests.Unit.OrmLiteGolden;

public class OrmLiteGoldenFixtureTests
{
    private const string FixturesDirectory = "tests/Unit/Neemle.OrmLite.Tests.Unit/OrmLiteGolden/Fixtures";
    private static readonly string[] PinnedFixtureDirectories = { "Core", "Golden" };

    [Fact]
    public void The_pinned_fixture_directories_hold_no_soft_delete_entity()
    {
        var root = RuntimeSources.LibraryRoot();
        var soft = PinnedSources(root).Where(s => s.Text.Contains("SoftDelete", StringComparison.Ordinal)).Select(s => s.Path).ToList();
        Assert.True(soft.Count == 0, "the golden pins non-soft entities only; these carry [SoftDelete]: " + string.Join(", ", soft));
    }

    private static IEnumerable<(string Path, string Text)> PinnedSources(string root) =>
        PinnedFixtureDirectories
            .SelectMany(d => Directory.GetFiles(Path.Combine(root, FixturesDirectory.Replace('/', Path.DirectorySeparatorChar), d), "*.cs", SearchOption.AllDirectories))
            .Select(f => (Path.GetRelativePath(root, f).Replace('\\', '/'), File.ReadAllText(f)));
}
