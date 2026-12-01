using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;

namespace Neemle.OrmLite.Tests.Unit.Comments;

// ORML-283: what PostgreSQL is sent for a comment op. The text is a string literal of the one quoting routine, so a
// quote is doubled, a backslash selects the escape-string form, and nothing in the text can end the statement.
public sealed class CommentRenderingTests
{
    private static IReadOnlyList<string> Render(params Node[] nodes) =>
        DdlCompiler.Render(nodes, PostgresProvider.Instance);

    [Fact(DisplayName = "PostgreSQL writes a table comment, a column comment and a removal as one statement each")]
    public void The_three_shapes()
    {
        Assert.Equal(["COMMENT ON TABLE \"docs\" IS 'the documents'"], Render(new SetComment("docs", null, "the documents")));
        Assert.Equal(["COMMENT ON COLUMN \"docs\".\"title\" IS 'the title'"], Render(new SetComment("docs", "title", "the title")));
        Assert.Equal(["COMMENT ON TABLE \"docs\" IS NULL"], Render(new SetComment("docs", null, null)));
        Assert.Equal(["COMMENT ON COLUMN \"docs\".\"title\" IS NULL"], Render(new SetComment("docs", "title", null)));
    }

    [Fact(DisplayName = "a replacement is the same statement as a first comment, and the builder renders the same text as the compiler")]
    public void A_replacement_is_the_same_statement()
    {
        var builder = new MigrationBuilder(PostgresProvider.Instance)
            .SetTableComment("docs", "first")
            .SetTableComment("docs", "second")
            .SetColumnComment("docs", "title", "third", PriorComment.Absent);

        Assert.Equal(
            [
                "COMMENT ON TABLE \"docs\" IS 'first'",
                "COMMENT ON TABLE \"docs\" IS 'second'",
                "COMMENT ON COLUMN \"docs\".\"title\" IS 'third'",
            ],
            builder.Render(PostgresProvider.Instance));
    }

    [Fact(DisplayName = "a table or column name holding a quote is quoted, and the prior never reaches the statement")]
    public void Names_are_quoted()
    {
        Assert.Equal(
            ["COMMENT ON COLUMN \"we\"\"ird\".\"co\"\"l\" IS 'x'"],
            Render(new SetComment("we\"ird", "co\"l", "x") { Prior = PriorComment.Was("old text") }));
    }

    public static TheoryData<string, string, string> Texts => new()
    {
        { "plain", "plain", "'plain'" },
        { "a quote", "it's", "'it''s'" },
        { "only a quote", "'", "''''" },
        { "a backslash selects the escape-string form", "a\\b", "E'a\\\\b'" },
        { "a backslash and a quote", "a\\'b", "E'a\\\\''b'" },
        { "a newline", "line one\nline two", "'line one\nline two'" },
        { "a carriage return and a newline", "a\r\nb", "'a\r\nb'" },
        { "non-ASCII", "Ünïcode ключ 日本", "'Ünïcode ключ 日本'" },
        { "a dollar tag", "$tag$ and $$ and $1", "'$tag$ and $$ and $1'" },
        { "a semicolon", "a; b", "'a; b'" },
        { "leading and trailing spaces", "  padded  ", "'  padded  '" },
        { "whitespace only", " ", "' '" },
        { "an injection-shaped text", "x'; DROP TABLE docs; --", "'x''; DROP TABLE docs; --'" },
        { "a second statement in the text", "a'; COMMENT ON TABLE \"u\" IS 'y", "'a''; COMMENT ON TABLE \"u\" IS ''y'" },
        { "a comment marker", "a -- b /* c */", "'a -- b /* c */'" },
        { "a percent and a colon", "50% :name @p1 ?", "'50% :name @p1 ?'" },
    };

    [Theory(DisplayName = "the comment text is one string literal, and every shape of text gives exactly one statement")]
    [MemberData(nameof(Texts))]
    public void The_text_is_one_literal(string why, string text, string literal)
    {
        var table = Render(new SetComment("docs", null, text));
        var column = Render(new SetComment("docs", "title", text));

        Assert.Equal(["COMMENT ON TABLE \"docs\" IS " + literal], table);
        Assert.Equal(["COMMENT ON COLUMN \"docs\".\"title\" IS " + literal], column);
        Assert.True(table.Count == 1 && column.Count == 1, why);
    }

    [Fact(DisplayName = "a text of ten thousand characters is written whole")]
    public void A_long_text()
    {
        var text = new string('x', 10_000);

        Assert.Equal(["COMMENT ON TABLE \"docs\" IS '" + text + "'"], Render(new SetComment("docs", null, text)));
    }

    [Fact(DisplayName = "the PostgreSQL serializer alone refuses a comment node: it reaches the serializer only after lowering")]
    public void The_serializer_refuses_an_unlowered_node()
    {
        var refusal = Assert.Throws<NotSupportedException>(() => new PostgresSerializer().Serialize(new SetComment("docs", null, "x")));

        Assert.Contains("SetComment", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("lowered", refusal.Message, StringComparison.Ordinal);
    }
}
