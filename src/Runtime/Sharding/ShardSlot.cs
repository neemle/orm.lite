namespace Neemle.OrmLite;

/// <summary>One slot of a shard layout: its explicit index and where its database file is (the location subset of
/// <see cref="OrmLiteOptions"/>: provider and path).</summary>
public sealed record ShardSlot(int Index, OrmLiteOptions Location);
