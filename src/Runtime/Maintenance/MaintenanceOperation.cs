namespace Neemle.OrmLite;

/// <summary>The maintenance operation a <see cref="IMaintenanceResult"/> or a diagnostics event reports on.</summary>
public enum MaintenanceOperation
{
    /// <summary>A checkpoint (<see cref="OrmMaintenance.CheckpointAsync"/>).</summary>
    Checkpoint = 1,
}
