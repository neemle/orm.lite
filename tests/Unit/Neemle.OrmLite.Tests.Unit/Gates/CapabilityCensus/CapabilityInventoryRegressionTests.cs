// Provenance (§3.3): ORML-338, FULL, round 1; reviewer-authored, placed unchanged except this header.
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Gates.CapabilityCensus;

public sealed class CapabilityInventoryRegressionTests
{
    private sealed class Sample<T> { }
    private sealed class Sample<T, U> { }

    [Fact]
    public void Different_generic_arities_have_distinct_surface_names()
    {
        Assert.NotEqual(
            CapabilityInventory.Name(typeof(Sample<>)),
            CapabilityInventory.Name(typeof(Sample<,>)));
    }

    [Fact]
    public void Duplicate_inventory_ids_are_refused()
    {
        var input = string.Join("\n",
            CapabilityInventory.Header,
            "feature.example\tfeature\tFirst\tdocs/example.md#a\t1\tExample.First\t-\t-",
            "feature.example\tfeature\tSecond\tdocs/example.md#b\t2\tExample.Second\t-\t-");

        Assert.Throws<FormatException>(() =>
        {
            _ = CapabilityInventory.Parse(input);
        });
    }
}
