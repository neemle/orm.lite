// Provenance (ORML-289, FULL, round 2): reviewer-authored, placed unchanged except this header.
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// Round two, Security (A), Unit tier: the JSON key is one quoted literal in the text each serializer writes, and the PostgreSQL
// reconcile block picks a dollar tag that the key cannot close.
public sealed class RoundTwoJsonKeyLiteralTests
{
    public static TheoryData<string, string, string> Keys => new()
    {
        { "a'b", "'a''b'", "'a''b'" },
        { "a''b", "'a''''b'", "'a''''b'" },
        { "a\\b", "E'a\\\\b'", "'a\\b'" },
        { "a\\", "E'a\\\\'", "'a\\'" },
        { "E'x'", "'E''x'''", "'E''x'''" },
        { "a\\'b", "E'a\\\\''b'", "'a\\''b'" },
        { "$drift$", "'$drift$'", "'$drift$'" },
        { "100%", "'100%'", "'100%'" },
        { "a)b", "'a)b'", "'a)b'" },
        { "a--b", "'a--b'", "'a--b'" },
        { "a;b", "'a;b'", "'a;b'" },
        { "a\nb", "'a\nb'", "'a\nb'" },
        { "a\rb", "'a\rb'", "'a\rb'" },
        { "a\tb", "'a\tb'", "'a\tb'" },
        { "a\u2028b", "'a\u2028b'", "'a\u2028b'" },
        { "\U0001F600", "'\U0001F600'", "'\U0001F600'" },
        { "a.b", "'a.b'", "'a.b'" },
        { "$.a", "'$.a'", "'$.a'" },
        { "a[0]", "'a[0]'", "'a[0]'" },
        { "a->b", "'a->b'", "'a->b'" },
        { "", "''", "''" },
    };

    public static TheoryData<string, string, string> Tags => new()
    {
        { "$drift$", "DO $driftx$", "DO $drift$" },
        { "$reconcile$", "DO $reconcilex$", "DO $reconcile$" },
    };

    [Theory(DisplayName = "the key is one quoted literal on each provider, an E-string on PostgreSQL exactly when it holds a backslash")]
    [MemberData(nameof(Keys))]
    public void Key_is_one_literal_on_each_provider(string key, string postgres, string sqlite)
    {
        var pg = Assert.Single(new MigrationBuilder(PostgresProvider.Instance)
            .CreateIndex("ix", "t", IndexTerm.JsonKeyOf("doc", key)).Render(PostgresProvider.Instance));
        var lite = Assert.Single(new MigrationBuilder(SqliteProvider.Instance)
            .CreateIndex("ix", "t", IndexTerm.JsonKeyOf("doc", key)).Render(SqliteProvider.Instance));

        Assert.Contains("(\"doc\" ->> " + postgres + ")", pg);
        Assert.Contains("orm_json_text(\"doc\", " + sqlite + ")", lite);
    }

    [Theory(DisplayName = "a key that holds the dollar tag of a reconcile block gets a longer tag, so the key cannot close the block")]
    [MemberData(nameof(Tags))]
    public void Dollar_key_cannot_close_the_block(string key, string tagged, string plain)
    {
        var text = string.Join("\n", DdlCompiler.Render([Reconcile(key)], PostgresProvider.Instance));

        Assert.Contains(tagged, text);
        Assert.Contains("END " + tagged.Substring(3), text);
        Assert.DoesNotContain(plain, text);
    }

    private static ReconcileIndexes Reconcile(string key) => new([new ReconcileIndex(
        new CreateIndex("ix", "docs", NodeList.Of([IndexTerm.JsonKeyOf("doc", key).ToNode()])),
        NodeList.Of([new ColumnRef("doc")]))]);
}
