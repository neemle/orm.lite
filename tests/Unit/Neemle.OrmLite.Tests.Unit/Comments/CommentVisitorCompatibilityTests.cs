// §803 reviewer test (ORML-283, FULL, round 1); placed as proposed. The only edits are this header, the Held constant and its use; the
// held tests are allow-listed in tests/unit-allowlist.txt (HELD per §803.8, routing item named in the constant).
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Unit.Comments;

public sealed class CommentVisitorCompatibilityTests
{
    private const string Held = "HELD (§803.8): ORML-402 owes policy: default body for INodeVisitor.Visit(SetComment)";

    [Fact(DisplayName = "INodeVisitor.Visit(SetComment) has a default body, so a visitor written before comments still compiles", Skip = Held)]
    public void The_new_visit_has_a_default()
    {
        var method = typeof(INodeVisitor).GetMethod(nameof(INodeVisitor.Visit), [typeof(SetComment)]);

        Assert.NotNull(method);
        Assert.False(method!.IsAbstract);
    }
}
