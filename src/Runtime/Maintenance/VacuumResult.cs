namespace Neemle.OrmLite;

/// <summary>
/// The outcome of a VACUUM: <see cref="MaintenanceStatus.Completed"/>, or <see cref="MaintenanceStatus.Busy"/> when the
/// provider's checkpoint before it answered busy and VACUUM was not sent.
/// </summary>
public sealed record VacuumResult(MaintenanceStatus Status) : IMaintenanceResult
{
    /// <inheritdoc />
    public MaintenanceOperation Operation => MaintenanceOperation.Vacuum;

    /// <inheritdoc />
    public bool IsComplete => Status == MaintenanceStatus.Completed;
}
