// §803 reviewer test (ORML-283, FULL, round 1); placed as proposed. The only edits are this header and the
// removal of the Held constant and of the Skip that used it: the test was HELD (§803.8) and allow-listed in
// tests/unit-allowlist.txt until owner decision V (ORML-402 comment f4ac9eb2-8fb7-4238-98b2-1b3145702ca1),
// which gave Visit(SetComment) a default body. The DisplayName text is unchanged, only split over two lines.
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Unit.Comments;

public sealed class CommentVisitorCompatibilityTests
{
    [Fact(
        DisplayName = "INodeVisitor.Visit(SetComment) has a default body, "
            + "so a visitor written before comments still compiles")]
    public void The_new_visit_has_a_default()
    {
        var method = typeof(INodeVisitor).GetMethod(nameof(INodeVisitor.Visit), [typeof(SetComment)]);

        Assert.NotNull(method);
        Assert.False(method!.IsAbstract);
    }
}
