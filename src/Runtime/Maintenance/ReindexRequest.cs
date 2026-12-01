namespace Neemle.OrmLite;

/// <summary>
/// A REINDEX of one table, one index, or the whole database. Naming both a table and an index is refused.
/// </summary>
public sealed record ReindexRequest
{
    /// <summary>
    /// The table whose indexes to rebuild, by its generated descriptor; null when not rebuilding one table.
    /// </summary>
    public EntityDescriptor? Table { get; init; }

    /// <summary>The one index to rebuild; null when not rebuilding one index.</summary>
    public IndexDescriptor? Index { get; init; }

    /// <summary>The command timeout, passed to the driver in whole seconds rounded up; null keeps the driver's
    /// default.</summary>
    public TimeSpan? Timeout { get; init; }
}
