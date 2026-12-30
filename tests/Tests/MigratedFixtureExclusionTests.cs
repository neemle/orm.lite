// Provenance (ORML-329, FULL, round 2, finding SIZE02): a reviewer-authored test under section 803.8.
using Xunit;

namespace Neemle.OrmLite.Tests.Gates;

public sealed class MigratedFixtureExclusionTests
{
    [Theory]
    [InlineData("Neemle.OrmLite.Tests.FixtureJob")]
    [InlineData("Neemle.OrmLite.Tests.FixtureDocument")]
    public void Legacy_does_not_compile_tier_exclusive_fixtures(
        string fullName)
    {
        var assembly = typeof(MigratedFixtureExclusionTests).Assembly;

        Assert.Null(assembly.GetType(fullName, throwOnError: false));
    }
}
