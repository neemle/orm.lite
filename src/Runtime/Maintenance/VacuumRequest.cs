namespace Neemle.OrmLite;

/// <summary>A VACUUM of the whole database.</summary>
public sealed record VacuumRequest
{
    /// <summary>The command timeout, passed to the driver in whole seconds rounded up; null keeps the driver's
    /// default.</summary>
    public TimeSpan? Timeout { get; init; }
}
