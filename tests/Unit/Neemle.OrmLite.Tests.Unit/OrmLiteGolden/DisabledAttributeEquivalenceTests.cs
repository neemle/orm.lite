// Provenance: ORML-335, section 803 FULL pass, round 2.
using Neemle.OrmLite.Tests;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.OrmLiteGolden;

public sealed class DisabledAttributeEquivalenceTests
{
    [Fact]
    public void Disabled_attribute_preserves_verbatim_spelling()
    {
        const string original = "[Audit] class C {}";
        const string changed = "[@Audit] class C {}";

        Assert.False(GeneratedCodeEquivalence.AreEquivalent(
            original, changed));

        Assert.False(GeneratedCodeEquivalence.AreEquivalent(
            "#if FEATURE\n" + original + "\n#endif\n",
            "#if FEATURE\n" + changed + "\n#endif\n"));
    }
}
