// Reviewer-authored test, source unchanged. Provenance: ORML-338, FULL, round 2 (pass after AD 39b85024).
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Gates.CapabilityCensus;

public sealed class MarkdownHtmlBlockReviewTests
{
    [Fact]
    public void Heading_like_text_in_an_html_block_has_no_anchor()
    {
        const string page = "<div>\n# Hidden\n</div>\n";

        Assert.Empty(MarkdownAnchors.Of(page));
    }
}
