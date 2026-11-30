namespace Neemle.OrmLite;

/// <summary>A checkpoint of the database's write-ahead log.</summary>
public sealed record CheckpointRequest
{
    /// <summary>The command timeout, passed to the driver in whole seconds rounded up; null keeps the driver's
    /// default.</summary>
    public TimeSpan? Timeout { get; init; }
}
