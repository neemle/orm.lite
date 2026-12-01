namespace Neemle.OrmLite;

/// <summary>The maintenance operation a <see cref="IMaintenanceResult"/> or a diagnostics event reports on.</summary>
public enum MaintenanceOperation
{
    /// <summary>A checkpoint (<see cref="OrmMaintenance.CheckpointAsync"/>).</summary>
    Checkpoint = 1,

    /// <summary>A VACUUM (<see cref="OrmMaintenance.VacuumAsync"/>).</summary>
    Vacuum,

    /// <summary>An ANALYZE (<see cref="OrmMaintenance.AnalyzeAsync"/>).</summary>
    Analyze,

    /// <summary>A REINDEX (<see cref="OrmMaintenance.ReindexAsync"/>).</summary>
    Reindex,

    /// <summary>An integrity check (<see cref="OrmMaintenance.CheckIntegrityAsync"/>).</summary>
    IntegrityCheck,

    /// <summary>
    /// The provider's cross-process enter or exit command of an exclusive scope
    /// (<see cref="OrmMaintenance.AcquireExclusiveAsync"/>).
    /// </summary>
    Exclusive,
}
