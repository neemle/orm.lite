// §803 reviewer test (ORML-283, FULL, round 1); placed as proposed. The only edits are this header, the Held constant and its use; the
// held tests are allow-listed in tests/unit-allowlist.txt (HELD per §803.8, routing item named in the constant).
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;

namespace Neemle.OrmLite.Tests.Unit.Comments;

public sealed class CommentLoneSurrogateTests
{
    private const string Held = "HELD (§803.8): ORML-398 owes CommentRules.Text routes through DdlLiterals.TextDefect (lone surrogate)";

    public static TheoryData<string, string> LoneSurrogates => new()
    {
        { "a lone high surrogate", "a\uD800b" },
        { "a lone low surrogate", "a\uDC00b" },
        { "a high surrogate at the end", "ab\uD83D" },
    };

    [Theory(DisplayName = "the builder refuses a comment text that is half of a surrogate pair, by the parameter name comment", Skip = Held)]
    [MemberData(nameof(LoneSurrogates))]
    public void The_builder_refuses_a_lone_surrogate(string why, string text)
    {
        var builder = new MigrationBuilder(PostgresProvider.Instance);

        var refusal = Assert.ThrowsAny<ArgumentException>(() => { builder.SetTableComment("docs", text); });

        Assert.Equal("comment", refusal.ParamName);
        Assert.Empty(builder.Nodes);
        Assert.False(string.IsNullOrEmpty(why));
    }

    [Theory(DisplayName = "DdlCompiler.Validate refuses a hand-built comment node holding that text, by the field name Text", Skip = Held)]
    [MemberData(nameof(LoneSurrogates))]
    public void Validate_refuses_a_lone_surrogate(string why, string text)
    {
        var refusal = Assert.ThrowsAny<ArgumentException>(
            () => { DdlCompiler.Validate(new SetComment("docs", null, text), PostgresProvider.Instance); });

        Assert.Equal("Text", refusal.ParamName);
        Assert.False(string.IsNullOrEmpty(why));
    }

    [Fact(DisplayName = "a valid surrogate pair, an emoji, is still a comment text")]
    public void A_valid_pair_is_accepted()
    {
        var builder = new MigrationBuilder(PostgresProvider.Instance).SetTableComment("docs", "emoji 😀");

        Assert.Equal("emoji 😀", Assert.IsType<SetComment>(Assert.Single(builder.Nodes)).Text);
    }
}
