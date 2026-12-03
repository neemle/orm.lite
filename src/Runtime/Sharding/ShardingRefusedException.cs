namespace Neemle.OrmLite;

/// <summary>
/// A sharding call that was refused before it changed or read anything it must not. The message carries a stable kind,
/// the stage and an opaque shard id only: never a path, a connection string, a key, a parameter or a native error.
/// </summary>
public sealed class ShardingRefusedException : InvalidOperationException
{
    public ShardingRefusedException(ShardingRefusalKind kind, string stage, string reason, string? shardId = null)
        : base(Text(kind, stage, reason, shardId))
    {
        Kind = kind;
        Stage = stage;
        ShardId = shardId;
    }

    public ShardingRefusalKind Kind { get; }

    /// <summary>The step that refused: layout, mapping, provider, admission, open, key, plan, migrate or
    /// dispose.</summary>
    public string Stage { get; }

    /// <summary>The opaque identifier of the slot (<c>slot-0</c>, <c>slot-1</c>, ...) or null when no slot is
    /// meant.</summary>
    public string? ShardId { get; }

    private static string Text(ShardingRefusalKind kind, string stage, string reason, string? shardId) =>
        $"sharding refused ({kind}) at {stage}" + (shardId is null ? "" : $" [{shardId}]") + ": " + reason;
}
