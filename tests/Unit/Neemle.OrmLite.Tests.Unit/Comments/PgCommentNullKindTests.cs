// Provenance (ORML-367, FULL, round 2): reviewer-authored, placed unchanged except this header.
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;

namespace Neemle.OrmLite.Tests.Unit.Comments;

// ORML-367 (round 2, F6-R2-4): the closed-set refusal shows the kind with TextDefects.Shown, which reads the text.
// A hand-built comment with no kind at all must be refused by name, as every other name slot refuses null, not crash.
public sealed class PgCommentNullKindTests
{
    [Fact(DisplayName = "a hand-built comment with no object kind is an ArgumentException named node, "
        + "not a null reference")]
    public void A_null_object_kind_is_refused_by_name()
    {
        var node = new PgComment(null!, new TableRef("docs"), null, new StringLit("x"));

        var error = Assert.ThrowsAny<ArgumentException>(() => DdlCompiler.Compile(node, PostgresProvider.Instance));

        Assert.Equal("node", error.ParamName);
    }
}
