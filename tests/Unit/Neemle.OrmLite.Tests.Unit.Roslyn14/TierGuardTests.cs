namespace Neemle.OrmLite.Tests.Unit.Roslyn14;

/// <summary> process:test-tiers: this assembly is a Unit-tier project and reaches no database engine. A test that
/// used a driver type would make it reference the driver, so the reference list is the guard (the same guard as the
/// Unit project's). </summary>
public sealed class TierGuardTests
{
    [Theory(DisplayName = "the Roslyn 4.14 harness references no database driver")]
    [InlineData("Npgsql")]
    [InlineData("Microsoft.Data.Sqlite")]
    [InlineData("SQLitePCLRaw.core")]
    public void No_driver_is_referenced(string driver) =>
        Assert.DoesNotContain(typeof(TierGuardTests).Assembly.GetReferencedAssemblies(), a => a.Name == driver);
}
