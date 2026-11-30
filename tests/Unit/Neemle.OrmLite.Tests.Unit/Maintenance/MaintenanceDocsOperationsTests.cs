using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Maintenance;

// D8 and D15.4: the docs page has a section per VACUUM, ANALYZE, REINDEX and integrity-check operation, each with its
// method and an example, and states their outcomes.
public sealed class MaintenanceDocsOperationsTests
{
    private static string Page => File.ReadAllText(Path.Combine(Repository.Root, "docs", "maintenance.md"));

    private static string Section(string heading)
    {
        var page = Page;
        var start = page.IndexOf("\n## " + heading + "\n", StringComparison.Ordinal);
        Assert.True(start >= 0, "docs/maintenance.md has no section '" + heading + "'");
        var end = page.IndexOf("\n## ", start + 4, StringComparison.Ordinal);
        return end < 0 ? page[start..] : page[start..end];
    }

    [Theory(DisplayName = "each of VACUUM, ANALYZE, REINDEX and the integrity check has a section with its method and" +
        " an example")]
    [InlineData("VACUUM", "VacuumAsync")]
    [InlineData("ANALYZE", "AnalyzeAsync")]
    [InlineData("REINDEX", "ReindexAsync")]
    [InlineData("Integrity check", "CheckIntegrityAsync")]
    public void Sections(string heading, string method)
    {
        var section = Section(heading);

        Assert.Contains(method, section, StringComparison.Ordinal);
        Assert.Contains("```csharp", section, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the page states the outcomes of the integrity check: IssuesFound, MaxFindings and Truncated")]
    public void Outcomes()
    {
        var page = Page;
        foreach (var fact in new[] { "IssuesFound", "MaxFindings", "Truncated" })
            Assert.Contains(fact, page, StringComparison.Ordinal);
    }
}
