using System.Data.Common;
using System.Text.RegularExpressions;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Integration.Admission;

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
}
