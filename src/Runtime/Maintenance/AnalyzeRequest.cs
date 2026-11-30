namespace Neemle.OrmLite;

/// <summary>An ANALYZE of one table, or of the whole database.</summary>
public sealed record AnalyzeRequest
{
    /// <summary>The table, by its generated descriptor; null analyzes the whole database.</summary>
    public EntityDescriptor? Table { get; init; }

    /// <summary>The command timeout, passed to the driver in whole seconds rounded up; null keeps the driver's
    /// default.</summary>
    public TimeSpan? Timeout { get; init; }
}
