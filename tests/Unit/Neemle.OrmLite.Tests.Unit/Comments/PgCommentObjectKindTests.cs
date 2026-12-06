using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;

namespace Neemle.OrmLite.Tests.Unit.Comments;

// ORML-367 (FULL round 1, found while reviewing the writer): PostgresSerializer wrote PgComment.ObjectKind verbatim, so
// a hand-built node could append a second statement. The kind is refused unless it is one of the seven the library
// writes itself (TABLE, COLUMN, VIEW, MATERIALIZED VIEW, INDEX, TRIGGER, SEQUENCE), with an ArgumentException "node".
public sealed class PgCommentObjectKindTests
{
    private static PgComment Comment(string kind) => new(kind, new TableRef("docs"), null, new StringLit("x"));

    [Theory(DisplayName = "every object kind the library writes is still written")]
    [InlineData("TABLE")]
    [InlineData("COLUMN")]
    [InlineData("VIEW")]
    [InlineData("MATERIALIZED VIEW")]
    [InlineData("INDEX")]
    [InlineData("TRIGGER")]
    [InlineData("SEQUENCE")]
    public void A_library_kind_is_written(string kind)
    {
        var statement = Assert.Single(DdlCompiler.Compile(Comment(kind), PostgresProvider.Instance));

        Assert.StartsWith("COMMENT ON " + kind + " ", statement.Text, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "an object kind outside the closed set is refused, so it cannot carry a second statement")]
    [InlineData("TABLE docs IS 'set'; DROP TABLE audit; --")]
    [InlineData("table")]
    [InlineData("TABLE ")]
    [InlineData("")]
    [InlineData("FUNCTION")]
    public void A_kind_outside_the_set_is_refused(string kind)
    {
        var error = Assert.Throws<ArgumentException>(
            () => DdlCompiler.Compile(Comment(kind), PostgresProvider.Instance));

        Assert.Equal("node", error.ParamName);
        Assert.Contains("PgComment.ObjectKind", error.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the refusal shows a control character of the kind as a code point")]
    public void The_refusal_message_shows_a_control_character_as_a_code_point()
    {
        var error = Assert.Throws<ArgumentException>(
            () => DdlCompiler.Compile(Comment("TABLE\n--"), PostgresProvider.Instance));

        Assert.Contains("TABLE<U+000A>--", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain('\n', error.Message);
    }
}
