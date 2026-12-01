namespace Neemle.OrmLite.Tests.Unit.Exclusive;

// AC-141-09: the docs say what is and is not excluded, who waits and for how long, what the timeout covers, what to do
// inside the scope, what an undisposed scope does, and the limits of the key and of the host spelling.
public sealed class ExclusiveDocsTests
{
    private static string Read(params string[] path) => File.ReadAllText(Path.Combine([Maintenance.Repository.Root, .. path]));

    private static string Section()
    {
        var page = Read("docs", "maintenance.md");
        var start = page.IndexOf("\n## Exclusive access\n", StringComparison.Ordinal);
        Assert.True(start >= 0, "docs/maintenance.md has no section 'Exclusive access'");
        var end = page.IndexOf("\n## ", start + 4, StringComparison.Ordinal);
        // The page is wrapped at 120 columns, so a phrase is looked for with its line breaks folded to single spaces.
        return System.Text.RegularExpressions.Regex.Replace(end < 0 ? page[start..] : page[start..end], @"\s+", " ");
    }

    [Fact(DisplayName = "the Exclusive access section has the method, an example and the request and scope types")]
    public void Method_and_example()
    {
        var section = Section();

        foreach (var fact in new[] { "AcquireExclusiveAsync", "```csharp", "ExclusiveRequest", "scope.Maintenance", "DisposeAsync",
            "await using" })
            Assert.Contains(fact, section, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the section states what is and is not excluded, and does not promise exclusion for clients that do" +
        " not take part")]
    public void Boundaries()
    {
        var section = Section();

        foreach (var fact in new[] { "Not excluded", "other SQLite processes", "direct clients", "migration runner's own lock",
            "does not take part", "every ORM caller", "is not affected", "OrmContext" })
            Assert.Contains(fact, section, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the section says every other caller waits until disposal or its own token, with nothing refused or" +
        " bounded, and that the Timeout covers the acquisition only")]
    public void Waiting_and_timeout()
    {
        var section = Section();

        foreach (var fact in new[] { "until the scope is disposed or their own token is cancelled", "nothing is refused",
            "TimeoutException", "OperationCanceledException", "never bounds how long you hold the scope" })
            Assert.Contains(fact, section, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the section names the nested-entry stall with its in-library instances and says to always pass a" +
        " Timeout or a token")]
    public void Nested_entry()
    {
        var section = Section();

        foreach (var fact in new[] { "Always pass a `Timeout` or a token", "a migration run", "open `UnitOfWork` or stream",
            "relation-loading or graph read", "acquiring twice", "wait for ever" })
            Assert.Contains(fact, section, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the section records why the scope takes no writer gate, the reserved advisory key and that" +
        " AdvisorySessionLocks users must not pick it, the host-spelling and null-key limits, and the undisposed scope")]
    public void Reasons_and_limits()
    {
        var section = Section();

        foreach (var fact in new[] { "takes no writer gate on purpose", "SqliteException", "5715715867062846284", "0x4F524D4C4558434C",
            "AdvisorySessionLocks", "alias", "gate of its own", "never disposed", "no finalizer",
            "InvalidOperationException", "ArgumentOutOfRangeException", "CapabilityNotSupportedException" })
            Assert.Contains(fact, section, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the section says where the barrier starts, the lock order for code that takes the writer gate itself, " +
        "that the scope's PostgreSQL session is its own and a lost session silently ends the cross-process lock, that " +
        "long-lived leases stall the drain, and the Timeout maximum and null")]
    public void Barrier_lock_order_session_and_limits()
    {
        var section = Section();

        foreach (var fact in new[] { "The barrier starts where the database's gate is raised", "after the engine's cross-process lock has been granted",
            "Code that takes the SQLite writer gate itself", "EnterWriteAsync", "in the same method that awaited the writer gate",
            "is let through that database's raised gate until the scope is granted", "scope's session is its own",
            "silently ends the cross-process lock", "AdvisorySessionLocks", "keep the acquisition waiting", "about 49 days",
            "null waits until the token is cancelled", "ObjectDisposedException", "limit of its own" })
            Assert.Contains(fact, section, StringComparison.Ordinal);
        Assert.Contains("CreateExclusiveDataSource", Read("CHANGELOG.md"), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the section avoids the words the maintenance page must not carry")]
    public void Forbidden_words()
    {
        var section = Section();

        foreach (var gone in new[] { "budget", "lock_timeout", "Partial", "NotRun", "NotWal", "VacuumFull", "CONCURRENTLY",
            "WalCheckpointMode" })
            Assert.DoesNotContain(gone, section, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the capability matrix, the diagnostics page and the changelog name the capability and the Exclusive" +
        " operation")]
    public void Other_pages()
    {
        var providers = Read("docs", "providers.md");
        var diagnostics = Read("docs", "diagnostics.md");
        var changelog = Read("CHANGELOG.md");

        Assert.Contains("| `ExclusiveMaintenance` |", providers, StringComparison.Ordinal);
        Assert.Contains("DatabaseKeyOf", providers, StringComparison.Ordinal);
        Assert.Contains("RenderExclusiveEnter", providers, StringComparison.Ordinal);
        Assert.Contains("`Exclusive`", diagnostics, StringComparison.Ordinal);
        Assert.Contains("AcquireExclusiveAsync", changelog, StringComparison.Ordinal);
        Assert.Contains("ExclusiveMaintenance", changelog, StringComparison.Ordinal);
    }
}
