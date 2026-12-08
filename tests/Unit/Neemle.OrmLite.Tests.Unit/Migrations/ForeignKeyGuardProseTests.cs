using System.Text.RegularExpressions;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// ORML-379 (QA finding F1 of the delta 5 head): the five-string AddForeignKey has no ifNotExists parameter; the members
// that have one are AddForeignKeyWithActions and AddCompositeForeignKey. A sentence of the docs or the changelog that
// puts ifNotExists (or the CatalogGuard warning ORMLITE063 it causes) on the bare name AddForeignKey is false, so no
// text may carry one.
public sealed class ForeignKeyGuardProseTests
{
    // The bare member name is AddForeignKey not followed by a letter, a digit or an opening parenthesis (so the two
    // longer names and a written-out call do not count); ifNotExists must be within 120 characters of it inside one
    // sentence (no full stop or semicolon between), before or after it.
    private const string Bare = @"(?<![\w.])(?:MigrationBuilder\.)?AddForeignKey(?![\w(])";

    private static readonly Regex FalseClaim = new(
        Bare + @"[^.;]{0,120}?ifNotExists|ifNotExists[^.;]{0,120}?" + Bare,
        RegexOptions.CultureInvariant);

    private static string Flat(string text) => Regex.Replace(text, @"\s+", " ");

    public static IEnumerable<string> Hits(string text) =>
        FalseClaim.Matches(Flat(text)).Select(m => m.Value);

    private static IEnumerable<string> PublicTexts()
    {
        var root = Maintenance.Repository.Root;
        foreach (var folder in new[] { "docs", "demo" })
            foreach (var file in Directory.EnumerateFiles(
                Path.Combine(root, folder), "*.md", SearchOption.AllDirectories))
                yield return file;
        yield return Path.Combine(root, "README.md");
        yield return Path.Combine(root, "CHANGELOG.md");
        yield return Path.Combine(root, "src", "PackageReadme", "README.md");
    }

    [Fact(DisplayName = "no doc, readme or changelog sentence gives the five-string AddForeignKey an ifNotExists")]
    public void No_text_puts_if_not_exists_on_the_bare_name()
    {
        var found = PublicTexts()
            .SelectMany(file => Hits(File.ReadAllText(file)).Select(hit => Path.GetFileName(file) + ": " + hit))
            .ToList();

        Assert.True(found.Count == 0,
            "AddForeignKey has no ifNotExists; name AddForeignKeyWithActions and AddCompositeForeignKey: "
            + string.Join(" | ", found));
    }

    [Theory(DisplayName = "the rule finds the three sentences that were false (the mutants)" +
        " and passes the corrected and the true ones")]
    [InlineData("an `ifNotExists` that is not a constant in `AddForeignKey`, `AddUniqueConstraint`" +
        " and `AddCheckConstraint` (`CatalogGuard`)", 1)]
    [InlineData("and an `AddForeignKey`, `AddUniqueConstraint` or `AddCheckConstraint` whose\n" +
        "`ifNotExists` is not a constant", 1)]
    [InlineData("the\n  `ifNotExists` of `AddForeignKey`, `AddUniqueConstraint` and `AddCheckConstraint`" +
        " (`CatalogGuard`)", 1)]
    [InlineData("the `ifNotExists` of `MigrationBuilder.AddForeignKey`", 1)]
    [InlineData("an `ifNotExists` that is not a constant in `AddForeignKeyWithActions`, `AddCompositeForeignKey`," +
        " `AddUniqueConstraint` and `AddCheckConstraint`", 0)]
    [InlineData("an `AddForeignKeyWithActions`, `AddCompositeForeignKey` or `AddUniqueConstraint`" +
        " whose `ifNotExists` is not a constant", 0)]
    [InlineData("`AddForeignKey` adds a key. `AddUniqueConstraint(..., ifNotExists: true)` adds a constraint", 0)]
    public void The_rule_has_teeth(string text, int expected) =>
        Assert.Equal(expected, Hits(text).Count());
}
