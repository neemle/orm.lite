using Xunit;

namespace Neemle.OrmLite.Tests.Integration.Maintenance;

// AC-134-05, AC-135-03/04, AC-136-02/03/04, AC-137-08, AC-138-10 against the throwaway PostgreSQL server.
public sealed class PostgresMaintenanceTests
{
    [PostgresFact(DisplayName = "PostgreSQL refuses the checkpoint by capability with no connection opened")]
    public async Task Refused()
    {
        await using var db = await PostgresDatabase.CreateAsync();
        var (maintenance, source) = db.Counting();

        var checkpoint = await Assert.ThrowsAsync<CapabilityNotSupportedException>(() => maintenance.CheckpointAsync());

        Assert.Equal(Capability.Checkpoint, checkpoint.Capability);
        Assert.Equal("postgres", checkpoint.Provider);
        Assert.Equal(0, source.Opens);
    }
}
