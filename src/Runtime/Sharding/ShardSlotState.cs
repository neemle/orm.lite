namespace Neemle.OrmLite;

/// <summary>What a read-only inspection found in one slot's file.</summary>
public sealed record ShardSlotState(bool Exists, IReadOnlyList<string> AppliedVersions)
{
    public static ShardSlotState Absent { get; } = new(false, []);
}
