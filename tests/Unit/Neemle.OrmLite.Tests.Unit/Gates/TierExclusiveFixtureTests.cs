// Provenance (ORML-329, FULL, round 1, finding SIZE01): a reviewer-authored test under section 803.8.
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Gates;

public sealed class TierExclusiveFixtureTests
{
    [Fact]
    public void Unit_does_not_compile_the_integration_only_job_fixture() =>
        Assert.Null(typeof(TierExclusiveFixtureTests).Assembly.GetType("Neemle.OrmLite.Tests.FixtureJob", throwOnError: false));
}
