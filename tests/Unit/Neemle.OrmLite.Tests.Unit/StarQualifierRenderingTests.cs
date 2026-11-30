using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit;

// ORML-181: the qualifier of a Star is written as the identifier the FROM clause names, on every provider. A name that
// bare spelling would change (mixed case, a quote, a space, a leading digit, nothing at all) is quoted with its embedded
// quote doubled; a plain lowercase name keeps its verbatim spelling, which the pinned `o.*` assertions rely on.
public sealed class StarQualifierRenderingTests
{
    private static readonly ISqlProvider[] Providers = [PostgresProvider.Instance, SqliteProvider.Instance];

    private static string Render(string? qualifier, string table, string? alias, ISqlProvider provider) =>
        StatementCompiler.Compile(new Select([new Star(qualifier)], new TableRef(table, alias)), provider,
            StatementKind.Read).Text;

    [Fact]
    public void A_mixed_case_qualifier_is_quoted_like_the_table_it_names()
    {
        foreach (var provider in Providers)
            Assert.Equal("SELECT \"Mixed\".* FROM \"Mixed\"", Render("Mixed", "Mixed", null, provider));
    }

    [Theory]
    [InlineData("a\"b", "\"a\"\"b\".*")]
    [InlineData("two words", "\"two words\".*")]
    [InlineData("1st", "\"1st\".*")]
    [InlineData("", "\"\".*")]
    [InlineData("o;x", "\"o;x\".*")]
    [InlineData("ÄB", "\"ÄB\".*")]
    public void A_qualifier_bare_spelling_would_change_is_quoted_and_escaped(string qualifier, string written)
    {
        foreach (var provider in Providers)
            Assert.Equal("SELECT " + written + " FROM \"t\"", Render(qualifier, "t", null, provider));
    }

    [Theory]
    [InlineData("o")]
    [InlineData("_x")]
    [InlineData("a_b1")]
    [InlineData("tags")]
    public void A_plain_lowercase_qualifier_keeps_its_verbatim_spelling(string qualifier)
    {
        foreach (var provider in Providers)
            Assert.Equal("SELECT " + qualifier + ".* FROM \"t\" " + qualifier, Render(qualifier, "t", qualifier, provider));
    }

    [Fact]
    public void No_qualifier_still_renders_a_bare_star()
    {
        foreach (var provider in Providers)
            Assert.Equal("SELECT * FROM \"t\"", Render(null, "t", null, provider));
    }
}
