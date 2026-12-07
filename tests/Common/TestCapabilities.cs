namespace Neemle.OrmLite.Tests;

// The capability sets of the test doubles (ORML-412 S7). A real provider states every capability one by one
// (CapabilitySet.Declare, which has no default level); a double that wants "all at one level" builds it here, in one
// place, from the enum, so that adding a capability does not touch fifty test sites. This is for doubles only: a
// provider that does the same restores the silent default the declaration was made to remove.
public static class TestCapabilities
{
    public static CapabilitySet All(Support level) =>
        CapabilitySet.Declare([.. Enum.GetValues<Capability>().Select(c => (c, level))]);

    public static CapabilitySet None() => All(Support.None);
}
