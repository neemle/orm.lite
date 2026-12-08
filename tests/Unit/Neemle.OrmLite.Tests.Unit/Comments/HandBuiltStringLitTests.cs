using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.Comments;

// ORML-399: DdlCompiler.Check (shared by Validate and Compile) holds every StringLit of a hand-built tree to what a SQL
// text literal can carry (the shared TextDefects through NameRules.Text, member StringLit.Value). Validate never
// serializes, so these cases use Validate wherever the SQL writer backstop of ORML-367 could otherwise be what refuses.
public sealed class HandBuiltStringLitTests
{
    private const string Member = "StringLit.Value";

    public static TheoryData<string, string> Defects => new()
    {
        { "a NUL", "a\0b" },
        { "a NUL at the start", "\0ab" },
        { "a NUL at the end", "ab\0" },
        { "a lone high surrogate", "a\uD800b" },
        { "a lone low surrogate", "a\uDC00b" },
        { "a high surrogate at the end", "ab\uD83D" },
    };

    public static TheoryData<string, string> Texts => new()
    {
        { "a valid surrogate pair", "a\uD83D\uDE00b" },
        { "a backslash", "a\\b" },
        { "quotes", "it's \"q\"" },
        { "non-ASCII text", "caf\u00E9 \u4E2D" },
        { "an empty text", "" },
        { "a statement-shaped text", "x'); DROP TABLE docs; --" },
    };

    private static readonly ISqlProvider[] Providers = [PostgresProvider.Instance, SqliteProvider.Instance];

    private static void AssertRefused(ArgumentException refusal, string literal)
    {
        Assert.Equal(Member, refusal.ParamName);
        Assert.Contains(Member, refusal.Message, StringComparison.Ordinal);
        Assert.DoesNotContain('\0', refusal.Message);
        // The refusal never repeats the value, neither raw nor as the message writer would show it.
        Assert.DoesNotContain(literal, refusal.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(TextDefects.Shown(literal), refusal.Message, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "a bare StringLit with a NUL or lone surrogate is refused by Validate and Compile")]
    [MemberData(nameof(Defects))]
    public void A_bare_literal_is_refused(string why, string text)
    {
        foreach (var provider in Providers)
        {
            var node = new StringLit(text);
            AssertRefused(Assert.ThrowsAny<ArgumentException>(() => DdlCompiler.Validate(node, provider)), text);
            AssertRefused(Assert.ThrowsAny<ArgumentException>(() => DdlCompiler.Compile(node, provider)), text);
        }
        Assert.False(string.IsNullOrEmpty(why));
    }

    [Theory(DisplayName = "a PgComment whose text is such a StringLit is refused by Validate, which never writes it")]
    [MemberData(nameof(Defects))]
    public void A_pg_comment_is_refused_by_validate(string why, string text)
    {
        var node = new PgComment("TABLE", new TableRef("docs"), null, new StringLit(text));

        var postgres = PostgresProvider.Instance;
        AssertRefused(Assert.ThrowsAny<ArgumentException>(() => DdlCompiler.Validate(node, postgres)), text);
        AssertRefused(Assert.ThrowsAny<ArgumentException>(() => DdlCompiler.Compile(node, postgres)), text);
        Assert.False(string.IsNullOrEmpty(why));
    }

    [Theory(DisplayName = "a StringLit inside a Script of data statements is refused wherever it stands")]
    [MemberData(nameof(Defects))]
    public void A_literal_inside_a_script_is_refused(string why, string text)
    {
        var columns = NodeList.Of([new ColumnRef("note")]);
        var script = new Script(NodeList.Of(
        [
            new InsertData("docs", columns, NodeList.Of([new StringLit("fine")])),
            new InsertData("docs", columns, NodeList.Of([new StringLit(text)])),
        ]));

        foreach (var provider in Providers)
        {
            AssertRefused(Assert.ThrowsAny<ArgumentException>(() => DdlCompiler.Validate(script, provider)), text);
            AssertRefused(Assert.ThrowsAny<ArgumentException>(() => DdlCompiler.Compile(script, provider)), text);
        }
        Assert.False(string.IsNullOrEmpty(why));
    }

    [Theory(DisplayName = "MigrationBuilder.Add does not check; Render refuses the node the same way")]
    [MemberData(nameof(Defects))]
    public void Add_defers_the_refusal_to_render(string why, string text)
    {
        var node = new PgComment("TABLE", new TableRef("docs"), null, new StringLit(text));

        var builder = new MigrationBuilder(PostgresProvider.Instance).Add(node);

        Assert.Single(builder.Nodes);
        AssertRefused(Assert.ThrowsAny<ArgumentException>(() => builder.Render(PostgresProvider.Instance)), text);
        Assert.False(string.IsNullOrEmpty(why));
    }

    [Theory(DisplayName = "a well-formed literal passes Validate and Compile unchanged on both providers")]
    [MemberData(nameof(Texts))]
    public void A_well_formed_text_passes(string why, string text)
    {
        foreach (var provider in Providers)
        {
            DdlCompiler.Validate(new StringLit(text), provider);
            Assert.Single(DdlCompiler.Compile(new StringLit(text), provider));
        }
        var comment = new PgComment("TABLE", new TableRef("docs"), null, new StringLit(text));
        DdlCompiler.Validate(comment, PostgresProvider.Instance);
        var statement = Assert.Single(DdlCompiler.Compile(comment, PostgresProvider.Instance));
        Assert.Contains("COMMENT ON TABLE", statement.Text, StringComparison.Ordinal);
        Assert.False(string.IsNullOrEmpty(why));
    }

    [Fact(DisplayName = "a StringLit with no value is refused as a null argument by the member name")]
    public void A_null_value_is_refused_by_member()
    {
        var refusal = Assert.Throws<ArgumentNullException>(
            () => DdlCompiler.Validate(new StringLit(null!), PostgresProvider.Instance));

        Assert.Equal(Member, refusal.ParamName);
    }

    [Fact(DisplayName = "the library's own typed literals, which hold no defect, still validate")]
    public void The_typed_literal_builders_still_pass()
    {
        var columns = NodeList.Of([new ColumnRef("note")]);
        var node = new InsertData("docs", columns, NodeList.Of([DdlLiterals.Of("a\uD83D\uDE00\\b")]));

        foreach (var provider in Providers)
            DdlCompiler.Validate(node, provider);
    }
}
