// Provenance (§3.3): ORML-338, FULL, round 2; reviewer-authored; only this header added and one literal wrapped.
using System;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Gates.CapabilityCensus;

public sealed class InventoryKindReviewTests
{
    [Fact]
    public void Misspelled_feature_kind_is_refused()
    {
        var input = CapabilityInventory.Header + "\n" +
            "feature.diagnostics\tfeatre\tSQL diagnostics\tdocs/diagnostics.md#x\t18\t" +
            "Neemle.OrmLite.StatementEvent\t-\t-\n";

        Assert.Throws<FormatException>(() => CapabilityInventory.Parse(input));
    }
}
