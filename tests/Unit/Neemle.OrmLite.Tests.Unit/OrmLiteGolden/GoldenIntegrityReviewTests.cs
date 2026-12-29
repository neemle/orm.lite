// §803 FULL, ORML-335, round 1 (fourth pass). Reviewer source, unchanged but for this header.
using System;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.OrmLiteGolden;

public sealed class GoldenIntegrityReviewTests
{
    [Theory]
    [InlineData("")]
    [InlineData("class Broken : MissingGoldenBaseType {}")]
    public void Broken_entity_output_refuses_capture(string text)
    {
        var generated = new[]
        {
            (Name: "OrmLite.Entities.0000.g.cs", Text: text)
        };

        Assert.NotNull(GoldenSources.CaptureRefusal(
            RuntimeSources.LibraryRoot(), generated));
    }

    [Fact]
    public void Disabled_verbatim_literal_preserves_line_endings()
    {
        const string left =
            "#if FEATURE\nclass C { const string S = @\"a\r\nb\"; }\n#endif\n";
        const string right =
            "#if FEATURE\nclass C { const string S = @\"a\nb\"; }\n#endif\n";

        Assert.False(GeneratedCodeEquivalence.AreEquivalent(left, right));
    }

    [Fact]
    public void Disabled_whitespace_difference_is_visible()
    {
        const string left = "#if FEATURE\nclass  C {}\n#endif\n";
        const string right = "#if FEATURE\nclass C {}\n#endif\n";

        var difference = GeneratedCodeEquivalence.Difference(left, right);

        Assert.NotNull(difference);
        Assert.Contains("class  C", difference!, StringComparison.Ordinal);
    }
}
