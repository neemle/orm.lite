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

    [Fact(DisplayName = "the defaults the section states are the defaults the factories give")]
    public async Task The_defaults_are_the_defaults_of_the_factories()
    {
        var section = Admission();
        await using var file = SqliteProviderFactory.Instance.CreateDataSource(
            new OrmLiteOptions { Provider = "sqlite", ConnectionString = "Data Source=admission-docs.db" }, DbLaneKind.Request);
        await using var server = PostgresProviderFactory.Instance.CreateDataSource(new OrmLiteOptions
        {
            Provider = "postgres", ConnectionString = "Host=db.example;Database=app;Username=u",
        }, DbLaneKind.Request);

        Assert.Equal(1, SqliteProviderFactory.Instance.DefaultMaxActive(file));
        Assert.True(SqliteProviderFactory.Instance.AdmissionPerDatabase);
        Assert.Equal(100, PostgresProviderFactory.Instance.DefaultMaxActive(server));
        foreach (var fact in new[] { "| SQLite | 1 connection per database |", "the driver's 100 when the connection string names none",
            "none when `Pooling` is off", "| Another provider | none, unless its factory states one |",
            "the Request and Background lanes and every context of that database in the process" })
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
            "No fairness beyond arrival order", "A second name for one SQLite file has its own place" })
            Assert.Contains(fact, section, StringComparison.Ordinal);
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
            "a second name for one SQLite file (a hard link) has its own queue", "Connections to one file are admitted one at a time" })
            Assert.Contains(fact, providers, StringComparison.Ordinal);
        foreach (var fact in new[] { "### Exclusive access and the admission queue", "the drain counts it",
            "The latency of the acquisition therefore grows with the queue depth", "A scope that is never disposed keeps the gate raised",
            "pass a `Timeout` to every `AcquireExclusiveAsync`",
            "A second hard-linked name of one file has its own gate and so its own admission slot (ORML-446)" })
            Assert.Contains(fact, maintenance, StringComparison.Ordinal);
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
}
