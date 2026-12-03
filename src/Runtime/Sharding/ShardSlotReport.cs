namespace Neemle.OrmLite;

/// <summary>The truth about one slot after a sharded migration: its opaque id, its outcome, whether this run created
/// the file, and the migration versions the file is known to hold.</summary>
public sealed record ShardSlotReport(
    string ShardId, ShardSlotOutcome Outcome, bool Created, IReadOnlyList<string> AppliedVersions);
