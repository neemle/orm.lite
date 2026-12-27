// Reviewer-authored test, source unchanged. Provenance: ORML-338, FULL, round 1 (pass after AD 39b85024).
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Gates.CapabilityCensus;

public sealed class MarkdownLinkReviewTests
{
    [Fact]
    public void Link_target_with_nested_parentheses_is_dropped()
    {
        Assert.Equal(
            new[] { "guide" },
            MarkdownAnchors.Of("# [Guide](folder_(one)/target)\n"));
    }
}
