using System.Text.RegularExpressions;

namespace Neemle.OrmLite.Tests.Unit.Gates.CapabilityCensus;

/// <summary>L1: the form of the gap list, one capability or feature id a line, in any order.</summary>
internal static class CapabilityGaps
{
    private static readonly Regex Id = InventoryRule.Exact(@"(capability|feature)\.[a-z0-9]+(-[a-z0-9]+)*");

    public static IReadOnlyList<string> Parse(string text)
    {
        var ids = InventoryRule.Lines(text);
        foreach (var id in ids)
        {
            InventoryRule.Require(Id.IsMatch(id), "L1: a gap line is a capability or feature id", id);
        }

        InventoryRule.Once(ids, "L1: a gap id is listed once");
        return ids;
    }
}
