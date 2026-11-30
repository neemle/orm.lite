namespace Neemle.OrmLite;

public sealed partial class OrmMaintenance
{
    /// <summary>
    /// Checkpoints the database's write-ahead log. <see cref="MaintenanceStatus.Busy"/> only when the command itself
    /// answers busy (a reader still needs the log). Refused on a provider without <see cref="Capability.Checkpoint"/>.
    /// </summary>
    public Task<CheckpointResult> CheckpointAsync(CheckpointRequest? request = null, CancellationToken ct = default)
    {
        request ??= new CheckpointRequest();
        ValidateTimeout(request.Timeout);
        var port = Require(Capability.Checkpoint, nameof(CheckpointAsync));
        var text = port.RenderCheckpoint();
        var timeout = CommandTimeoutSeconds(request.Timeout);
        return RunAsync(
            true,
            async connection => new CheckpointResult(await CommandAsync(
                connection, text, MaintenanceOperation.Checkpoint, timeout,
                reader => port.ReadCheckpointAsync(reader, ct), ct)),
            ct);
    }
}
