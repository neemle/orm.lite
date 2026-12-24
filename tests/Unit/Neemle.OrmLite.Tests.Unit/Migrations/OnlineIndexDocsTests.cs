namespace Neemle.OrmLite.Tests.Unit.Migrations;

public sealed class OnlineIndexDocsTests
{
    private const string Heading = "### Build an index without blocking writes (PostgreSQL)";

    private static string Read(params string[] path) => File.ReadAllText(Path.Combine([Maintenance.Repository.Root, .. path]))
        .Replace("\r\n", "\n", StringComparison.Ordinal);

    private static string Section()
    {
        var page = Read("docs", "migrations.md");
        var from = page.IndexOf(Heading, StringComparison.Ordinal);
        Assert.True(from >= 0, "the section is missing");
        var to = page.IndexOf("\n## ", from, StringComparison.Ordinal);
        return page[from..to].Replace('\n', ' ');
    }

    [Theory(DisplayName = "the online index section names the members, the provider rule, the one-operation rule and the invalid leftover")]
    [InlineData("`MigrationBuilder.CreateIndexConcurrently`")]
    [InlineData("`CreateUniqueIndexConcurrently`")]
    [InlineData("SQLite states it `None`")]
    [InlineData("refused by name before any statement")]
    [InlineData("**One operation per migration.**")]
    [InlineData("The library never drops it")]
    [InlineData("only then records the version")]
    [InlineData("**Down** is the plain `DropIndex`")]
    public void Key_claims(string claim) => Assert.Contains(claim, Section(), StringComparison.Ordinal);

    [Fact(DisplayName = "the page no longer says the library has no online build, and the capability matrix and changelog name it")]
    public void Other_pages()
    {
        Assert.DoesNotContain("the library has no online build", Read("docs", "migrations.md"), StringComparison.Ordinal);
        Assert.Contains("| `OnlineIndex` |", Read("docs", "providers.md"), StringComparison.Ordinal);
        var changelog = Read("CHANGELOG.md");
        Assert.Contains("CreateUniqueIndexConcurrently", changelog, StringComparison.Ordinal);
        Assert.Contains("Capability.OnlineIndex", changelog, StringComparison.Ordinal);
    }
}
