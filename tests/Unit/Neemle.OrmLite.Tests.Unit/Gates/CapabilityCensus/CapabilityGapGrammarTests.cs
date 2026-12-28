using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Gates.CapabilityCensus;

public sealed class CapabilityGapGrammarTests
{
    [Theory(DisplayName = "L1: capability and feature ids, one a line in any order, are admitted")]
    [InlineData("", 0)]
    [InlineData("feature.b\ncapability.a\n", 2)]
    [InlineData("feature.b\r\ncapability.a", 2)]
    public void The_admitted_lists_parse(string text, int count) =>
        Assert.Equal(count, CapabilityGaps.Parse(text).Count);

    [Theory(DisplayName = "L1: a blank line, a comment, padding, an exception id or a repeated id is refused")]
    [InlineData("G0", "\n")]
    [InlineData("G0", "feature.a\n\n")]
    [InlineData("G0", "feature.a\r")]
    [InlineData("L1", "# gaps\n")]
    [InlineData("L1", " feature.a\n")]
    [InlineData("L1", "feature.a \n")]
    [InlineData("L1", "exception.packaging\n")]
    [InlineData("L1", "feature.A\n")]
    [InlineData("L1", "feature.a\nfeature.a\n")]
    public void A_malformed_list_is_refused(string rule, string text)
    {
        var refusal = Assert.Throws<FormatException>(() => { _ = CapabilityGaps.Parse(text); });
        Assert.StartsWith(rule + ":", refusal.Message);
    }
}
