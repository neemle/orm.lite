// Reviewer-authored test, source unchanged. Provenance: ORML-338, FULL, round 2 (pass after AD 39b85024).
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Gates.CapabilityCensus;

public sealed class SurfaceMatchingReviewTests
{
    [Fact]
    public void Exact_token_does_not_cover_a_name_with_a_trailing_newline()
    {
        var rows = CapabilityInventory.Parse(
            CapabilityInventory.Header + "\n" +
            "feature.example\tfeature\tExample\tdocs/a.md#b\t1\t" +
            "Example.Type\t-\t-\n");

        string[] names = ["Example.Type\n"];

        Assert.Equal(names, CapabilityInventory.Unmatched(names, rows));
        Assert.Equal(["Example.Type"], CapabilityInventory.Stale(names, rows));
    }
}
