namespace Neemle.OrmLite.Tests.Unit;

/// <summary>
/// process:test-tiers: the Unit tier reaches no database engine. A test that used a driver type would make this assembly
/// reference the driver, so the reference list is the guard.
/// </summary>
public sealed class TierGuardTests
{
    [Theory(DisplayName = "the Unit tier references no database driver")]
    [InlineData("Npgsql")]
    [InlineData("Microsoft.Data.Sqlite")]
    [InlineData("SQLitePCLRaw.core")]
    public void No_driver_is_referenced(string driver) =>
        Assert.DoesNotContain(typeof(TierGuardTests).Assembly.GetReferencedAssemblies(), a => a.Name == driver);
}
