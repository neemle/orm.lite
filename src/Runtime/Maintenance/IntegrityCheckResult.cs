namespace Neemle.OrmLite;

/// <summary>
/// The outcome of an integrity check: <see cref="MaintenanceStatus.Completed"/> with no findings, or
/// <see cref="MaintenanceStatus.IssuesFound"/> with the first <c>MaxFindings</c> of them.
/// <see cref="Truncated"/> is true when the check reported more.
/// </summary>
public sealed record IntegrityCheckResult(
    MaintenanceStatus Status, IReadOnlyList<IntegrityFinding> Findings, bool Truncated) : IMaintenanceResult
{
    /// <inheritdoc />
    public MaintenanceOperation Operation => MaintenanceOperation.IntegrityCheck;

    /// <inheritdoc />
    public bool IsComplete => Status == MaintenanceStatus.Completed;
}
