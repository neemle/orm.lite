using System.Data;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Maintenance;

// D15.1 results and exceptions, and D15.3 port defaults.
public sealed class MaintenanceContractTests
{
    [Fact(DisplayName = "each result names its operation and is complete exactly when Completed")]
    public void Results()
    {
        Assert.Equal(MaintenanceOperation.Checkpoint, new CheckpointResult(MaintenanceStatus.Completed).Operation);
        Assert.True(new CheckpointResult(MaintenanceStatus.Completed).IsComplete);
        Assert.False(new CheckpointResult(MaintenanceStatus.Busy).IsComplete);
    }

    [Fact(DisplayName = "the enums hold only the neutral members: three statuses, six operations, five capabilities")]
    public void Neutral_members()
    {
        Assert.Equal(["Completed", "Busy", "IssuesFound"], Enum.GetNames<MaintenanceStatus>());
        Assert.Equal(1, (int)MaintenanceStatus.Completed);
        Assert.Equal(["Checkpoint", "Vacuum", "Analyze", "Reindex", "IntegrityCheck", "Exclusive"],
            Enum.GetNames<MaintenanceOperation>());
        var capabilities = Enum.GetNames<Capability>();
        foreach (var gone in new[] { "WalCheckpoint", "VacuumFull", "VacuumTable", "ReindexConcurrently" })
            Assert.DoesNotContain(gone, capabilities);
        foreach (var kept in new[] { "Checkpoint", "Vacuum", "Analyze", "Reindex", "IntegrityCheck" })
            Assert.Contains(kept, capabilities);
    }

    [Fact(DisplayName = "ThrowIfNotComplete passes a complete result and throws MaintenanceIncompleteException" +
        " carrying the result otherwise")]
    public void Throw_if_not_complete()
    {
        new CheckpointResult(MaintenanceStatus.Completed).ThrowIfNotComplete();
        var busy = new CheckpointResult(MaintenanceStatus.Busy);

        var thrown = Assert.Throws<MaintenanceIncompleteException>(() => busy.ThrowIfNotComplete());

        Assert.Same(busy, thrown.Result);
        Assert.Equal("maintenance operation Checkpoint ended Busy, not Completed.", thrown.Message);
        Assert.Throws<ArgumentNullException>(() => ((IMaintenanceResult)null!).ThrowIfNotComplete());
    }

    [Fact(DisplayName = "MaintenanceUnexpectedResponseException names the operation and the detail")]
    public void Unexpected_message()
    {
        var thrown = new MaintenanceUnexpectedResponseException(MaintenanceOperation.Checkpoint,
            "expected one row, got none.");

        Assert.Equal(MaintenanceOperation.Checkpoint, thrown.Operation);
        Assert.Equal("maintenance operation Checkpoint got an answer the provider does not recognise: expected one" +
            " row, got none.", thrown.Message);
    }

    [Fact(DisplayName = "the port's defaults throw NotSupportedException naming the member")]
    public async Task Port_defaults()
    {
        IMaintenanceProvider port = new BarePort();
        using var reader = new DataTableReader(new DataTable());

        Assert.Contains("RenderCheckpoint", Assert.Throws<NotSupportedException>(() => port.RenderCheckpoint()).Message,
            StringComparison.Ordinal);
        Assert.Contains("ReadCheckpointAsync",
            (await Assert.ThrowsAsync<NotSupportedException>(() => port.ReadCheckpointAsync(reader, default).AsTask()))
                .Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the checkpoint request carries only a timeout")]
    public void Request_shapes()
    {
        static string[] Props(Type t) => [.. t.GetProperties().Select(p => p.Name).Where(n => n != "EqualityContract")
            .Order()];

        Assert.Equal(["Timeout"], Props(typeof(CheckpointRequest)));
    }
}
