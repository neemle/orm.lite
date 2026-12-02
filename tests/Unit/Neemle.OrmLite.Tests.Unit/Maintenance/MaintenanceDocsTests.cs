using System.Text.RegularExpressions;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Maintenance;

// D8 and D15.4: one short docs page, linked from the docs index, with a checkpoint section and nothing deleted.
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
        Assert.Contains("(maintenance.md)", File.ReadAllText(Path.Combine(Repository.Root, "docs", "README.md")),
            StringComparison.Ordinal);

    [Theory(DisplayName = "each operation has a section with its method and an example")]
    [InlineData("Checkpoint", "CheckpointAsync")]
    public void Sections(string heading, string method)
    {
        var section = Section(heading);

        Assert.Contains(method, section, StringComparison.Ordinal);
        Assert.Contains("```csharp", section, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the page states the outcomes: Completed and Busy, errors as they are, the" +
        " unexpected-answer exception, ThrowIfNotComplete and the refusals")]
    public void Outcomes()
    {
        var page = Page;
        foreach (var fact in new[]
        {
            "MaintenanceStatus.Busy", "MaintenanceUnexpectedResponseException", "ThrowIfNotComplete",
                "CapabilityNotSupportedException",
            "CommandTimeout", "propagate",
        })
            Assert.Contains(fact, page, StringComparison.Ordinal);
    }

    // The text of a repository file with every run of white space as one space, so a sentence wrapped over lines is found.
    private static string Flat(params string[] path) =>
        Regex.Replace(File.ReadAllText(Path.Combine([Repository.Root, .. path])), @"\s+", " ");

    [Fact(DisplayName = "the pages state that a maintenance statement covers the provider's read of the answer, and the" +
        " changelog names both behaviour changes")]
    public void Statement_covers_the_read()
    {
        var diagnostics = Flat("docs", "diagnostics.md");
        Assert.Contains("cover executing the command, the provider's reading of the answer and disposing the reader",
            diagnostics, StringComparison.Ordinal);
        Assert.Contains("An ordinary reader statement ends when its reader opens", diagnostics, StringComparison.Ordinal);
        Assert.Contains("even when `StatementLevel` is `None`", diagnostics, StringComparison.Ordinal);
        Assert.Contains("With every level `None` nothing is reported", diagnostics, StringComparison.Ordinal);
        Assert.Contains("the read's exception is the one the caller receives", diagnostics, StringComparison.Ordinal);
        Assert.Contains("covering the read of the answer", Flat("docs", "maintenance.md"), StringComparison.Ordinal);

        var changelog = Flat("CHANGELOG.md");
        var at = changelog.IndexOf("ORML-295", StringComparison.Ordinal);
        Assert.True(at >= 0, "CHANGELOG.md has no entry for ORML-295");
        var entry = changelog[at..];
        Assert.Contains("`Elapsed` of a maintenance event now includes the provider's read of the answer", entry,
            StringComparison.Ordinal);
        Assert.Contains("A failing read is now the event's `Error`", entry, StringComparison.Ordinal);
        Assert.Contains("with every level `None` nothing is reported", entry, StringComparison.Ordinal);
        Assert.Contains("the caller now gets the read's exception", entry, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "nothing D15 deleted is documented: no modes, budget, lock_timeout or holder refusal")]
    public void Nothing_deleted_is_documented()
    {
        var page = Page;
        foreach (var gone in new[]
        {
            "WalCheckpointMode", "VacuumMode", "AnalyzeScope", "ReindexScope", "ReindexMode", "IntegrityCheckMode",
                "CheckpointWalAsync",
            "lock_timeout", "budget", "NotRun", "NotWal", "Partial", "VacuumFull", "CONCURRENTLY",
        })
            Assert.DoesNotContain(gone, page, StringComparison.Ordinal);
    }
}
