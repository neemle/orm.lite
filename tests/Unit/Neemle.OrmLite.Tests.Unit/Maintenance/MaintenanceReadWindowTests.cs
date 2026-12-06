using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Maintenance;

// ORML-506, ADR 02f12522 v2 D5: the provider's read of a maintenance answer runs while the reader is still open, and
// the library disposes the reader only after the read. One operation (the integrity check) suffices: the library's
// one RunMaintenanceAsync Answer serves all five. The double observes its OWN state at the moment the provider
// touches it, so the oracle is not derived from the library's code.
public sealed class MaintenanceReadWindowTests
{
    [Fact(DisplayName = "the provider's read runs while the reader is open, and the reader is disposed after it")]
    public async Task Reader_is_open_when_the_provider_reads()
    {
        var rig = Rig.Of(j => new ScriptedProvider(j) { AdvancesResultSet = true });
        var reader = new ScriptedReader(rig.Journal);
        rig.Ops.Answer = () => reader;

        await rig.Maintenance.CheckIntegrityAsync();

        Assert.False(reader.ClosedAtNextResult);
        Assert.True(reader.IsClosed);
    }
}
