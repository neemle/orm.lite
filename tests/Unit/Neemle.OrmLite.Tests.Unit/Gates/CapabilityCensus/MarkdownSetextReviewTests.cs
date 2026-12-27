// Reviewer-authored test, source unchanged. Provenance: ORML-338, FULL, round 1 (pass after AD 39b85024).
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Gates.CapabilityCensus;

public sealed class MarkdownSetextReviewTests
{
    [Fact]
    public void Setext_heading_has_an_anchor()
    {
        Assert.Contains("installation-guide",
            MarkdownAnchors.Of("Installation guide\n==================\n"));
    }
}
