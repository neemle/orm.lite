using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Maintenance;

// D8 and D15.4: one short docs page, linked from the docs index, with a section per operation and nothing deleted.
public sealed class MaintenanceDocsTests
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

    [Fact(DisplayName = "the docs index links the maintenance page")]
    public void Linked() =>
        Assert.Contains("(maintenance.md)", File.ReadAllText(Path.Combine(Repository.Root, "docs", "README.md")), StringComparison.Ordinal);

    [Theory(DisplayName = "each operation has a section with its method and an example")]
    [InlineData("Checkpoint", "CheckpointAsync")]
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

    [Fact(DisplayName = "the page states the outcomes: Completed and Busy, errors as they are, the unexpected-answer exception, ThrowIfNotComplete and the refusals")]
    public void Outcomes()
    {
        var page = Page;
        foreach (var fact in new[]
        {
            "MaintenanceStatus.Busy", "MaintenanceUnexpectedResponseException", "ThrowIfNotComplete", "CapabilityNotSupportedException",
            "IssuesFound", "MaxFindings", "Truncated", "CommandTimeout", "propagate",
        })
            Assert.Contains(fact, page, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "nothing D15 deleted is documented: no modes, budget, lock_timeout or holder refusal")]
    public void Nothing_deleted_is_documented()
    {
        var page = Page;
        foreach (var gone in new[]
        {
            "WalCheckpointMode", "VacuumMode", "AnalyzeScope", "ReindexScope", "ReindexMode", "IntegrityCheckMode", "CheckpointWalAsync",
            "lock_timeout", "budget", "NotRun", "NotWal", "Partial", "VacuumFull", "CONCURRENTLY",
        })
            Assert.DoesNotContain(gone, page, StringComparison.Ordinal);
    }
}
