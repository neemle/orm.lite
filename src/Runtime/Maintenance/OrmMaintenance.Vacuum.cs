namespace Neemle.OrmLite;

public sealed partial class OrmMaintenance
{
    /// <summary>
    /// Runs VACUUM of the whole database. A provider that checkpoints before VACUUM (SQLite) runs its checkpoint first,
    /// under the same gate entry and on the same connection: a busy checkpoint returns
    /// <see cref="MaintenanceStatus.Busy"/> and VACUUM is not sent.
    /// </summary>
    public Task<VacuumResult> VacuumAsync(VacuumRequest? request = null, CancellationToken ct = default)
    {
        request ??= new VacuumRequest();
        ValidateTimeout(request.Timeout);
        var port = Require(Capability.Vacuum, nameof(VacuumAsync));
        var checkpoint = port.CheckpointsBeforeVacuum ? port.RenderCheckpoint() : null;
        var text = port.RenderVacuum();
        var timeout = CommandTimeoutSeconds(request.Timeout);
        return RunAsync(
            true,
            async connection =>
            {
                if (checkpoint is not null
                    && await CommandAsync(connection, checkpoint, MaintenanceOperation.Vacuum, timeout,
                        reader => port.ReadCheckpointAsync(reader, ct), ct) == MaintenanceStatus.Busy)
                    return new VacuumResult(MaintenanceStatus.Busy);
                await CommandAsync(connection, text, MaintenanceOperation.Vacuum, timeout, Done, ct);
                return new VacuumResult(MaintenanceStatus.Completed);
            },
            ct,
            dispatchBeforeIo: port.RequiresAsyncDispatch(MaintenanceOperation.Vacuum));
    }
}
