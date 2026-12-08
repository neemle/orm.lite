using System.Text.RegularExpressions;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// ORML-379 (QA finding F1 of the delta 5 head): the five-string AddForeignKey has no ifNotExists parameter; the members
// that have one are AddForeignKeyWithActions and AddCompositeForeignKey. A sentence of the docs or the changelog that
// puts ifNotExists (or the CatalogGuard warning ORMLITE063 it causes) on the bare name AddForeignKey is false, so no
// text may carry one. Two more claims of the same item were false and are refused the same way: that the derived Down
// of a migration that holds a foreign key add is DropForeignKey without saying that a guarded add (ifNotExists) has no
// derived inverse, and that DropForeignKeyGuarded drops a constraint of any kind (it drops foreign keys only; the
// member for any kind is DropConstraint).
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

    // A sentence is what the flattened text holds between a full stop and the next capital letter or code span.
    private static readonly Regex SentenceBreak = new(@"(?<=[.!?]) (?=[A-Z`*])", RegexOptions.CultureInvariant);

    private static readonly Regex DerivedInverse = new(@"derived `?(Down|inverse)", RegexOptions.CultureInvariant);

    private static readonly Regex PlainDrop = new(@"DropForeignKey(?!Guarded)", RegexOptions.CultureInvariant);

    // What makes a sentence about the derived Down of the foreign key adds true: it says which adds it is about.
    private static readonly Regex NamesTheGuard = new(
        @"unguarded|plain|guarded add|no derived|ifNotExists", RegexOptions.CultureInvariant);

    // DropForeignKeyGuarded, then "and" a second member and a plural verb "drop" with "any kind": the verb is shared.
    private static readonly Regex SharedAnyKind = new(
        @"\band\b.{0,60}\bdrop\b.{0,40}any kind", RegexOptions.CultureInvariant);

    public static IEnumerable<string> SentenceHits(string text) =>
        SentenceBreak.Split(Flat(text)).Where(sentence =>
            (DerivedInverse.IsMatch(sentence) && PlainDrop.IsMatch(sentence) && !NamesTheGuard.IsMatch(sentence))
            || (sentence.Contains("DropForeignKeyGuarded", StringComparison.Ordinal)
                && SharedAnyKind.IsMatch(sentence)));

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

    [Fact(DisplayName = "no sentence gives a guarded foreign key add the derived Down of the plain one, or gives" +
        " DropForeignKeyGuarded the any-kind drop of DropConstraint")]
    public void No_text_overstates_the_inverse_or_the_kind()
    {
        var found = PublicTexts()
            .SelectMany(file => SentenceHits(File.ReadAllText(file))
                .Select(hit => Path.GetFileName(file) + ": " + hit[..Math.Min(hit.Length, 110)]))
            .ToList();

        Assert.True(found.Count == 0,
            "a guarded add has no derived inverse, and only DropConstraint drops any kind: "
            + string.Join(" | ", found));
    }

    [Theory(DisplayName = "the sentence rules find the two false forms (the mutants) and pass the corrected and the" +
        " true ones")]
    [InlineData("Each adds one named constraint, and the derived `Down` of a migration that holds any of them is" +
        " `DropForeignKey(name, table)`, so a migration made of them needs no `Down` of its own.", 1)]
    [InlineData("The derived `Down` of a migration that holds an unguarded add is `DropForeignKey(name, table)`, so a" +
        " migration made of such adds needs no `Down` of its own. An add with `ifNotExists` has no derived inverse," +
        " so a migration that holds one writes its own `Down`.", 0)]
    [InlineData("`DropForeignKeyGuarded(name, table, ifExists)` (the guarded drop of foreign keys only;" +
        " `DropForeignKey(name, table)` stays the one member of its name) and the new" +
        " `DropConstraint(table, name, ifExists)` drop a named constraint of any kind, and an absent one is no error" +
        " with `ifExists`.", 1)]
    [InlineData("`DropForeignKeyGuarded(name, table, ifExists)` is the guarded drop of foreign keys only, and the new" +
        " `DropConstraint(table, name, ifExists)` drops a named constraint of any kind.", 0)]
    [InlineData("**`DropForeignKeyGuarded(name, table, ifExists)`** and **`DropConstraint(table, name, ifExists)`**" +
        " drop a constraint; the first drops foreign keys only and takes the name first, the second drops any kind" +
        " and takes the table first.", 0)]
    public void The_sentence_rules_have_teeth(string text, int expected) =>
        Assert.Equal(expected, SentenceHits(text).Count());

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
