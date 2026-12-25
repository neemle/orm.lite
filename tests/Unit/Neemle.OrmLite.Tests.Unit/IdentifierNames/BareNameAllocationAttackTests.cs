// Provenance (item ORML-407, pass FULL, round 1): reviewer proposal, written from its recorded input and assertions.
using Neemle.OrmLite.Sql;

namespace Neemle.OrmLite.Tests.Unit.IdentifierNames;

public sealed class BareNameAllocationAttackTests
{
    private const int Calls = 10000;

    [Fact(DisplayName = "holding a short bare name to the limit allocates nothing per name")]
    public void A_short_bare_name_costs_no_allocation()
    {
        var writer = new SqlWriter(("postgres", 63));
        writer.BareName("alias").Bare("alias");

        var start = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < Calls; i++) writer.BareName("alias");
        var middle = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < Calls; i++) writer.Bare("alias");
        var end = GC.GetAllocatedBytesForCurrentThread();

        Assert.True(middle - start - (end - middle) < 8L * Calls);
    }
}
