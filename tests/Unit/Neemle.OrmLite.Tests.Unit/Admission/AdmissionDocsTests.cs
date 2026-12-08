using System.Data.Common;
using System.Text.RegularExpressions;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.Admission;

// ORML-142 S13 (AC-142-08): the docs say what the admission queue is, its settings and defaults (read back from the
// options and the factories, so a doc that names a key or a number the code does not have fails), what it never does,
// and the consequences that cannot be mitigated: a second lease in one flow waits, a leaked connection keeps its place,
// overload is latency and no error, the writer holder's bound is its own lease parallelism, and a shared source's limit
// counts this library's leases only.
public sealed class AdmissionDocsTests
{
    private static string Read(params string[] path) =>
        Regex.Replace(File.ReadAllText(Path.Combine([Maintenance.Repository.Root, .. path])), @"\s+", " ");

    // The page is wrapped at 120 columns, so a phrase is looked for with its line breaks folded to single spaces.
    private static string Admission()
    {
        var page = Read("docs", "configuration.md");
        var start = page.IndexOf("## Admission queue ", StringComparison.Ordinal);
        Assert.True(start >= 0, "docs/configuration.md has no section 'Admission queue'");
        var end = page.IndexOf(" ## Connection URLs", start, StringComparison.Ordinal);
        return end < 0 ? page[start..] : page[start..end];
    }

    [Fact(DisplayName = "every Admission setting the docs name binds, and every setting the options have is named in the docs")]
    public void The_settings_named_are_the_settings_there_are()
    {
        var section = Admission();
        var named = Regex.Matches(section, @"OrmLite:Admission:[A-Za-z]+:[A-Za-z]+").Select(m => m.Value).Distinct().Order().ToArray();

        Assert.Equal(["OrmLite:Admission:Background:MaxActive", "OrmLite:Admission:Request:MaxActive"], named);
        foreach (var key in named)
            Assert.Equal(3, Bound(key));
        Assert.Contains("OrmLite__Admission__Request__MaxActive", section, StringComparison.Ordinal);
        Assert.Contains("options.Admission.Request.MaxActive", section, StringComparison.Ordinal);

        static int? Bound(string key)
        {
            var options = OrmLiteOptions.FromSettings([new(key, "3")]);
            return key.Contains("Request", StringComparison.Ordinal) ? options.Admission.Request.MaxActive
                : options.Admission.Background.MaxActive;
        }
    }

    [Fact(DisplayName = "the section says the queue is on by default, never rejects, and has no length limit, timeout, priority or switch, and that cancellation is the only exit")]
    public void What_the_queue_is()
    {
        var section = Admission();

        foreach (var fact in new[] { "on by default and has no switch", "never rejects a caller", "no length limit, no timeout and no priority",
            "in the order they arrived", "the only way out of it is the caller's own cancellation", "OperationCanceledException",
            "There is no setting for a queue length, a queue timeout or an Ops-lane limit", "ArgumentOutOfRangeException",
            "before the provider or any pool is created" })
            Assert.Contains(fact, section, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the section says what holds a place, what never takes one, the order with the exclusive gate and what the driver's pool still does")]
    public void What_takes_a_place()
    {
        var section = Admission();

        foreach (var fact in new[] { "A unit of work or a stream keeps its place from the moment it opens its connection until it ends",
            "The Ops lane, the maintenance calls and the connection of an exclusive maintenance scope are never queued",
            "The order is the gate of an exclusive scope first", "then the queue, then the open",
            "The driver's pool still does its own work", "pool exhausted", "brings the driver's wait and its pool-exhausted error back",
            "one pool for all three of its lanes", "are not applied to it" })
            Assert.Contains(fact, section, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the section states the writer holder's bound as its own lease parallelism, never as one lease")]
    public void The_writer_holder_bound()
    {
        var section = Admission();

        foreach (var fact in new[] { "admitted without waiting for a place", "every lease taken by the tasks that flow forks",
            "exceed the limit by the writer holder's own lease parallelism", "N for a flow that forks N" })
            Assert.Contains(fact, section, StringComparison.Ordinal);
        Assert.DoesNotContain("at most one", section, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("only one lease", section, StringComparison.OrdinalIgnoreCase);
    }

    [Fact(DisplayName = "the section states the shared-source rule with its three residuals")]
    public void The_shared_source_rule()
    {
        var section = Admission();

        foreach (var fact in new[] { "Two contexts built from one `OrmLiteOptions.ReplicaDataSource` share that one limit",
            "counts this library's leases only", "leave `Maximum Pool Size` headroom for them",
            "A provider that reports no database key gives one limit per context, not per source",
            "above the pool's `Maximum Pool Size` brings the driver's wait and its pool-exhausted error back",
            "two contexts with their own settings do not share it" })
            Assert.Contains(fact, section, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the section states that there is no fail-fast and no observability, what a waiter costs, and the host's duty to bound concurrency and pass request-scoped tokens")]
    public void No_fail_fast_and_no_observability()
    {
        var section = Admission();

        foreach (var fact in new[] { "There is no fail-fast and no observability", "growing latency and memory",
            "exposes no queue depth or wait time and logs none", "a list node, a task completion source, a cancellation registration",
            "a gate ticket", "the not-yet-opened connection object", "the captured context of the waiting flow",
            "no per-waiter size is measured or promised", "bound its own concurrency upstream", "a token tied to the request",
            "a token that never fires is no way out" })
            Assert.Contains(fact, section, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the section states the nested-lease wait, the leaked connection, the Timeout on every exclusive acquisition and the SQLite single place")]
    public void Nested_leases_and_leaks()
    {
        var section = Admission();

        foreach (var fact in new[] { "A second lease in one flow waits", "waits until its token is cancelled", "Nothing detects it",
            "A connection that is never closed keeps its place", "There is no lease timeout",
            "stalls that database for every lane and context until the process ends",
            "pass a `Timeout` to every `AcquireExclusiveAsync`", "the Request and Background lanes share one place",
            "No fairness beyond arrival order" })
            Assert.Contains(fact, section, StringComparison.Ordinal);
        // ORML-446 (s701.1): the hard-link line changed with the behaviour; each new sentence is pinned, each old one is asserted absent.
        foreach (var fact in new[] { "A second name for one SQLite file shares the place of the first name seen, where the host can tell",
            "a hard link to a file takes the key of the first name seen for it",
            "verified in CI on Linux, implemented from the platform documentation and not exercised in CI on Windows and macOS",
            "on any other host a hard link is a different key and has a place of its own" })
            Assert.Contains(fact, section, StringComparison.Ordinal);
        foreach (var gone in new[] { "A second name for one SQLite file has its own place",
            "a hard link to a file is a different key until the gate itself is fixed" })
            Assert.DoesNotContain(gone, section, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the section states that a caller who stops waiting without cancelling stays queued, that a lane limit is private to its context, and that a hand-built GatedDataSource is not limited")]
    public void Abandoned_waiters_lane_limits_and_hand_built_sources()
    {
        var section = Admission();

        foreach (var fact in new[] { "A caller that stops waiting without cancelling stays queued",
            "Only the caller's token takes a waiter out of the queue", "opens a connection nobody receives",
            "Cancel the token you gave the call when you stop waiting for it",
            "it is private to that lane of that context",
            "A `GatedDataSource` you build by hand is not limited", "has no plan and queues nobody" })
            Assert.Contains(fact, section, StringComparison.Ordinal);
        Assert.Contains("a `GatedDataSource` built by hand has no admission plan and is not limited",
            Read("docs", "providers.md"), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the provider page states the two factory members and their pure-function rule, and the maintenance page the acquisition latency")]
    public void The_provider_and_maintenance_pages()
    {
        var providers = Read("docs", "providers.md");
        var maintenance = Read("docs", "maintenance.md");

        foreach (var fact in new[] { "### Admission queue", "IProviderFactory.DefaultMaxActive(DbDataSource source)",
            "must be a pure function of the source", "IProviderFactory.AdmissionPerDatabase", "A value below 1 is refused when the context opens",
            "Connections to one file are admitted one at a time" })
            Assert.Contains(fact, providers, StringComparison.Ordinal);
        // ORML-446 (s701.1): the hard-link sentences changed with the behaviour; each new sentence is pinned, each old one is asserted absent.
        foreach (var fact in new[] { "The names of one SQLite file that the host can tell are one file", "share one queue, as they share one gate",
            "The key is the canonical name of the first name seen for the file",
            "a hard link and a bind mount of one file share the gate of the first name seen",
            "hard links are verified in CI, bind mounts could not be tested there",
            "implemented from the platform documentation, not exercised in CI on this platform",
            "the key stays the canonical path and a hard-linked name has a gate of its own, as before",
            "is the answer of the file identity and not a promise: none of it is tested in CI",
            "a manual run on macOS (APFS) gave one id for the two normalisations of one name",
            "Residuals: R1", "R2 when the first name's file is replaced", "R3 at most 256 names wait", "R4 the file can change between two reads",
            "R5 an inode number is not unique among live files" })
            Assert.Contains(fact, providers, StringComparison.Ordinal);
        foreach (var gone in new[] { "a second name for one SQLite file (a hard link) has its own queue",
            "Unicode normalisation variants are not recognised",
            "Hard links, bind mounts, network shares, Windows short and UNC names and Unicode normalisation variants that reach one file by two names are not recognised" })
            Assert.DoesNotContain(gone, providers, StringComparison.Ordinal);
        foreach (var fact in new[] { "### Exclusive access and the admission queue", "the drain counts it",
            "The latency of the acquisition therefore grows with the queue depth", "A scope that is never disposed keeps the gate raised",
            "pass a `Timeout` to every `AcquireExclusiveAsync`" })
            Assert.Contains(fact, maintenance, StringComparison.Ordinal);
        // ORML-446 (s701.1): the hard-link sentence changed with the behaviour; each new sentence is pinned, the old one is asserted absent.
        foreach (var fact in new[] { "takes the gate and so the admission slot of the first name seen for it (ORML-446)",
            "verified in CI on Linux, implemented from the platform documentation and not exercised in CI on Windows and macOS",
            "a hard-linked name still has its own gate and its own admission slot" })
            Assert.Contains(fact, maintenance, StringComparison.Ordinal);
        Assert.DoesNotContain("A second hard-linked name of one file has its own gate and so its own admission slot (ORML-446)",
            maintenance, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the changelog names the setting keys, the defaults and the one visible change")]
    public void The_changelog_entry()
    {
        var changelog = Read("CHANGELOG.md");
        var start = changelog.IndexOf("Connection admission queue, on by default", StringComparison.Ordinal);
        Assert.True(start >= 0, "CHANGELOG.md has no admission entry");
        var entry = changelog[start..Math.Min(changelog.Length, start + 2500)];

        foreach (var fact in new[] { "OrmLite:Admission:Request:MaxActive", "OrmLite:Admission:Background:MaxActive",
            "SQLite one connection per database", "`Maximum Pool Size`", "IProviderFactory.DefaultMaxActive(DbDataSource)",
            "IProviderFactory.AdmissionPerDatabase", "waits in order instead of getting the driver's pool-exhausted" })
            Assert.Contains(fact, entry, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the docs and the changelog state the glibc and kernel floor of the hard-link read, the platforms without it, the cost of a first use, the residuals R3 and R6 and what is not verified (ORML-446 verification)")]
    public void The_hard_link_docs_state_the_floor_the_cost_and_the_residuals()
    {
        var providers = Read("docs", "providers.md");
        var maintenance = Read("docs", "maintenance.md");
        var configuration = Read("docs", "configuration.md");
        var changelog = Read("CHANGELOG.md");
        const string NoRead = "musl (Alpine) and Bionic, BSD, a glibc before 2.28, a kernel before 4.11, a big-endian CPU and any other operating system";

        foreach (var fact in new[] { "On Linux with glibc 2.28 or later (the first with the `statx` wrapper) and a kernel 4.11 or later",
            "Where the identity is not read (" + NoRead + ")",
            "opens no file on Linux (`statx`) and on macOS (`getattrlist`), and on Windows is a zero-access open of the file, one query and a close",
            "at most 2 x 256 + 2 = 514 reads, 4 for one waiting name and 8 for three",
            "The call that registers the 256th file also sweeps and reads every registered first name once (257 reads there when no name is waiting, more when waiting names resolve in the same call), and the next sweep comes when the registry holds twice what is left, and never before 256 entries",
            "There is no cache of a name's answer", "it has no other cap",
            "R6 a read that fails (a descriptor limit, an I/O error, a changed permission) counts as no identity for that call",
            "a name whose own read fails keeps its path key",
            "Not verified (ORML-446): any run on Windows", "(APFS, HFS+) and on a network volume",
            "a zero-access open on Windows against the share modes of other handles", "Windows long paths",
            "inode behaviour on any file system but the one CI mounts" })
            Assert.Contains(fact, providers, StringComparison.Ordinal);
        Assert.DoesNotContain("one metadata call that opens no file, and nothing is cached", providers, StringComparison.Ordinal);
        Assert.DoesNotContain("any other host that is not Linux, Windows or macOS", providers, StringComparison.Ordinal);
        foreach (var fact in new[] { "the key is the canonical name of the first name seen for the file",
            "Linux needs glibc 2.28 or later and a kernel 4.11 or later",
            "On musl (Alpine) and Bionic, on BSD, on an older glibc or kernel, on a big-endian CPU and on any other host a hard-linked name still has its own gate" })
            Assert.Contains(fact, maintenance, StringComparison.Ordinal);
        foreach (var gone in new[] { "the key is the canonical name of the file", "none of those named above" })
            Assert.DoesNotContain(gone, maintenance, StringComparison.Ordinal);
        foreach (var fact in new[] { "Linux needs glibc 2.28 or later and a kernel 4.11 or later",
            "On musl (Alpine) and Bionic, on BSD, on an older glibc or kernel, on a big-endian CPU and on any other host a hard link is a different key" })
            Assert.Contains(fact, configuration, StringComparison.Ordinal);
        foreach (var fact in new[] { "On Linux (glibc 2.28 or later, kernel 4.11 or later) hard links are recognised",
            "Where the read is not available (musl (Alpine) and Bionic, BSD, a glibc before 2.28, a kernel before 4.11, a big-endian CPU, any other operating system, a host that cannot read a file id) the path key is kept",
            "up to 2 x 256 + 2 = 514 reads", "(257 reads when no name is waiting); there is no per-name cache",
            "a name dropped from the full waiting list (R3)", "a name or a first name whose read failed once (R6)",
            "Not verified: any run on Windows" })
            Assert.Contains(fact, changelog, StringComparison.Ordinal);
        Assert.DoesNotContain("nothing is cached", changelog, StringComparison.Ordinal);
    }
}
