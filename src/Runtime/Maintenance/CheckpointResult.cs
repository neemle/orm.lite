namespace Neemle.OrmLite;

/// <summary>
/// The outcome of a checkpoint: <see cref="MaintenanceStatus.Completed"/> or <see cref="MaintenanceStatus.Busy"/>.
/// </summary>
public sealed record CheckpointResult(MaintenanceStatus Status) : IMaintenanceResult
{
    /// <inheritdoc />
    public MaintenanceOperation Operation => MaintenanceOperation.Checkpoint;

    /// <inheritdoc />
    public bool IsComplete => Status == MaintenanceStatus.Completed;
}
