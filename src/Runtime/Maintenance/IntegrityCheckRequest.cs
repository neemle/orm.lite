namespace Neemle.OrmLite;

/// <summary>An integrity check of the whole database.</summary>
public sealed record IntegrityCheckRequest
{
    /// <summary>The largest <see cref="MaxFindings"/> a request may ask for.</summary>
    public const int MaxFindingsLimit = 10_000;

    /// <summary>
    /// How many findings to return, 1 to <see cref="MaxFindingsLimit"/>; more set
    /// <see cref="IntegrityCheckResult.Truncated"/>.
    /// </summary>
    public int MaxFindings { get; init; } = 100;

    /// <summary>The command timeout, passed to the driver in whole seconds rounded up; null keeps the driver's
    /// default.</summary>
    public TimeSpan? Timeout { get; init; }
}
