namespace Neemle.OrmLite;

/// <summary>What is known about one slot's file after a sharded migration; never a statement about the other
/// files.</summary>
public enum ShardSlotOutcome
{
    /// <summary>Nothing was done to this slot: the run was refused before it began, or stopped earlier.</summary>
    NotStarted,

    /// <summary>The slot's file was found unusable by the read-only preflight; no file was changed.</summary>
    Refused,

    /// <summary>The file already held every version of the plan.</summary>
    AlreadyCurrent,

    /// <summary>The run committed every version of the plan that the file lacked.</summary>
    Applied,

    /// <summary>The run stopped on this slot; <see cref="ShardSlotReport.AppliedVersions"/> is what the file was
    /// observed to hold afterwards, which can include versions that committed before the stop.</summary>
    Failed,

    /// <summary>The run stopped on this slot and the file could not be observed afterwards, so what it holds is
    /// unknown.</summary>
    Unknown,
}
