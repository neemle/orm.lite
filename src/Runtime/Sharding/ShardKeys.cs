namespace Neemle.OrmLite;

/// <summary>The two mapped properties a sharded table is addressed by: the routing key (a non-null <c>long</c>) and the
/// caller-assigned <c>Guid</c> primary key. Each is a property name (use <c>nameof</c>) and the direct read of it; the
/// reads are plain delegates, never compiled from an expression and never found by reflection.</summary>
public sealed record ShardKeys<T>(string ShardProperty, Func<T, long> Shard, string IdProperty, Func<T, Guid> Id)
    where T : class;
