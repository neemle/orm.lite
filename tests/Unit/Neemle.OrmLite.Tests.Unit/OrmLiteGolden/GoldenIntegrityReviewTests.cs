// §803 FULL, ORML-335, round 1 (fourth pass), as resupplied in round 2. Reviewer source. The disputed, not admitted
// line-ending proposal of the same file is not here; its dispute is with the owner.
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
    public void Disabled_whitespace_difference_is_visible()
    {
        const string left = "#if FEATURE\nclass  C {}\n#endif\n";
        const string right = "#if FEATURE\nclass C {}\n#endif\n";

        var difference = GeneratedCodeEquivalence.Difference(left, right);

        Assert.NotNull(difference);
        Assert.Contains("class  C", difference!, StringComparison.Ordinal);
    }
}
