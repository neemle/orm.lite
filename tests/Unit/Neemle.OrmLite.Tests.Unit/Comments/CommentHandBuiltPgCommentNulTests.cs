// §803 reviewer test (ORML-283, FULL, round 1); placed as proposed. The only edits are this header, the Held constant and its use; the
// held tests are allow-listed in tests/unit-allowlist.txt (HELD per §803.8, routing item named in the constant).
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;

namespace Neemle.OrmLite.Tests.Unit.Comments;

public sealed class CommentHandBuiltPgCommentNulTests
{
    private const string Held = "HELD (§803.8): ORML-399 owes DdlCompiler.Check refuses a NUL in a hand-built StringLit";

    [Fact(DisplayName = "a hand-built PgComment whose text holds a NUL is refused by DdlCompiler.Compile", Skip = Held)]
    public void A_pg_comment_with_a_nul_is_refused()
    {
        var node = new PgComment("TABLE", new TableRef("docs"), null, new StringLit("a\0b"));

        Assert.ThrowsAny<ArgumentException>(() => { DdlCompiler.Compile(node, PostgresProvider.Instance); });
    }

    [Fact(DisplayName = "a bare string literal holding a NUL is refused by DdlCompiler.Validate, wherever it sits", Skip = Held)]
    public void A_bare_string_literal_with_a_nul_is_refused()
    {
        Assert.ThrowsAny<ArgumentException>(() => { DdlCompiler.Validate(new StringLit("a\0b"), PostgresProvider.Instance); });
    }
}
