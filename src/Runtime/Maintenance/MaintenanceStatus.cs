namespace Neemle.OrmLite;

/// <summary>How a maintenance command ended, as the command itself answered.</summary>
public enum MaintenanceStatus
{
    /// <summary>The command did all of its work.</summary>
    Completed = 1,

    /// <summary>The command itself answered that it could not finish (a SQLite checkpoint a reader still
    /// needs).</summary>
    Busy,

    /// <summary>The integrity check ran and reported problems; they are in the result.</summary>
    IssuesFound,
}
