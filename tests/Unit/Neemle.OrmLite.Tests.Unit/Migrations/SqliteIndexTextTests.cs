using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// ORML-353 (D1) and ORML-409 (C1): the SQLite reconcile replaces a stored index when its text is not the text the
// declaration renders. The compare reads both texts as SQLite tokens: white space and comments between tokens mean
// nothing, the clause IF NOT EXISTS directly after the INDEX word is dropped, and everything else, a quoted literal or
// identifier as its decoded value included, is compared exactly.
public sealed class SqliteIndexTextTests
{
    private const string Head = "CREATE UNIQUE INDEX \"uq\" ON \"members\" (\"email\") WHERE \"status\" = ";

    private const string Plain = "CREATE INDEX \"ix\" ON \"t\" (\"a\")";

    private const string Unique = "CREATE UNIQUE INDEX \"uq\" ON \"members\" (\"email\")";

    private static string Filter(string literal) => Head + literal;

    [Theory(DisplayName = "texts that differ only by the clause after INDEX, white space or comments are one index")]
    [InlineData(Unique, "CREATE UNIQUE INDEX IF NOT EXISTS \"uq\" ON \"members\" (\"email\")")]
    [InlineData(Unique, "CREATE UNIQUE INDEX if  not\nexists \"uq\" ON \"members\" (\"email\")")]
    [InlineData(Plain, "CREATE INDEX IF NOT EXISTS \"ix\" ON \"t\" (\"a\")")]
    [InlineData("CREATE INDEX \"ix\" ON \"t\" (\"a\", \"b\")", "CREATE   INDEX\t\"ix\"\r\nON \"t\"(\"a\",\"b\")")]
    [InlineData(Plain, "CREATE INDEX \"ix\" /* why */ ON \"t\" (\"a\") -- tail")]
    [InlineData(Plain, "CREATE INDEX [ix] ON `t` (\"a\")")]
    public void The_same_index_is_the_same(string stored, string desired)
    {
        Assert.True(SqliteIndexText.Same(stored, desired));
        Assert.True(SqliteIndexText.Same(desired, stored));
    }

    [Theory(DisplayName = "a literal that differs by a character, white space, case or the clause is another filter")]
    [InlineData("'x'", "'y'")]
    [InlineData("'a  b'", "'a b'")]
    [InlineData("'a\nb'", "'a b'")]
    [InlineData("'a\tb'", "'a b'")]
    [InlineData("' a'", "'a'")]
    [InlineData("'a '", "'a'")]
    [InlineData("'a IF NOT EXISTS b'", "'a b'")]
    [InlineData("'IF NOT EXISTS '", "''")]
    [InlineData("'if not exists'", "'IF NOT EXISTS'")]
    [InlineData("'A'", "'a'")]
    [InlineData("'it''s'", "'its'")]
    [InlineData("'a -- b'", "'a '")]
    [InlineData("'a /* b */ c'", "'a  c'")]
    [InlineData("'a'", "\"a\"")]
    public void A_literal_is_compared_as_it_is(string stored, string desired)
    {
        Assert.False(SqliteIndexText.Same(Filter(stored), Filter(desired)));
        Assert.False(SqliteIndexText.Same(Filter(desired), Filter(stored)));
        Assert.True(SqliteIndexText.Same(Filter(stored), Filter(stored)));
        Assert.True(SqliteIndexText.Same(Filter(stored), Filter(stored).Replace(" = ", "=", StringComparison.Ordinal)));
    }

    [Theory(DisplayName = "a quoted identifier is compared by its decoded value: a doubled quote is one quote")]
    [InlineData("CREATE INDEX \"a  b\" ON \"t\" (\"c\")", "CREATE INDEX \"a b\" ON \"t\" (\"c\")")]
    [InlineData("CREATE INDEX \"a\"\"b\" ON \"t\" (\"c\")", "CREATE INDEX \"ab\" ON \"t\" (\"c\")")]
    [InlineData("CREATE INDEX \"ix\" ON \"t\" (\"a IF NOT EXISTS b\")", "CREATE INDEX \"ix\" ON \"t\" (\"a b\")")]
    public void A_quoted_name_is_compared_as_it_is(string stored, string desired) =>
        Assert.False(SqliteIndexText.Same(stored, desired));

    [Fact(DisplayName = "the head and the terms are compared: unique is not plain, a table or term is another index")]
    public void The_head_and_the_terms_are_compared()
    {
        Assert.False(SqliteIndexText.Same(Plain, "CREATE UNIQUE INDEX \"ix\" ON \"t\" (\"a\")"));
        Assert.False(SqliteIndexText.Same(Plain, "CREATE INDEX \"ix\" ON \"t\" (\"a\" DESC)"));
        Assert.False(SqliteIndexText.Same(Plain, "CREATE INDEX \"ix\" ON \"u\" (\"a\")"));
        Assert.False(SqliteIndexText.Same(Plain, "CREATE INDEX \"iy\" ON \"t\" (\"a\")"));
        Assert.False(SqliteIndexText.Same(Plain, Plain + " WHERE \"a\" IS NOT NULL"));
    }

    [Theory(DisplayName = "IF NOT EXISTS is dropped only directly after the INDEX word, not elsewhere in the text")]
    [InlineData("CREATE INDEX \"ix\" IF NOT EXISTS ON \"t\" (\"a\")")]
    [InlineData("CREATE INDEX \"ix\" ON \"t\" (\"a\") IF NOT EXISTS")]
    [InlineData("CREATE INDEX \"ix\" ON \"t\" (\"a\", IF NOT EXISTS)")]
    [InlineData("CREATE INDEX IF NOT EXISTS IF NOT EXISTS \"ix\" ON \"t\" (\"a\")")]
    [InlineData("CREATE INDEX IF NOT \"ix\" ON \"t\" (\"a\")")]
    public void The_clause_is_dropped_only_after_the_index_word(string desired) =>
        Assert.False(SqliteIndexText.Same(Plain, desired));
}
