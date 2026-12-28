// Reviewer-authored test, source unchanged. Provenance: ORML-338, FULL, round 2 (pass after AD 39b85024).
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Gates.CapabilityCensus;

public sealed class MarkdownNestedLabelReviewTests
{
    [Fact]
    public void Link_target_is_dropped_when_the_label_contains_brackets()
    {
        Assert.Equal(
            ["outer-inner"],
            MarkdownAnchors.Of("# [Outer [inner]](target)\n"));
    }
}
