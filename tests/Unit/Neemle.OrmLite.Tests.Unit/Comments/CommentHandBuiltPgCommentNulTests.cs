// §803 reviewer test (ORML-283, FULL, round 1); placed as proposed. The only edits are this header and the removal
// of the Held constant and its use, when ORML-399 added the StringLit refusal in DdlCompiler.Check.
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;

namespace Neemle.OrmLite.Tests.Unit.Comments;

public sealed class CommentHandBuiltPgCommentNulTests
{
    [Fact(DisplayName = "a hand-built PgComment whose text holds a NUL is refused by DdlCompiler.Compile")]
    public void A_pg_comment_with_a_nul_is_refused()
    {
        var node = new PgComment("TABLE", new TableRef("docs"), null, new StringLit("a\0b"));

        Assert.ThrowsAny<ArgumentException>(() => { DdlCompiler.Compile(node, PostgresProvider.Instance); });
    }

    [Fact(DisplayName = "a bare string literal holding a NUL is refused by DdlCompiler.Validate, wherever it sits")]
    public void A_bare_string_literal_with_a_nul_is_refused()
    {
        Assert.ThrowsAny<ArgumentException>(() => { DdlCompiler.Validate(new StringLit("a\0b"), PostgresProvider.Instance); });
    }
}
