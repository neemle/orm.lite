namespace Neemle.OrmLite;

/// <summary>A request for an exclusive maintenance scope (<see cref="OrmMaintenance.AcquireExclusiveAsync"/>).</summary>
public sealed record ExclusiveRequest
{
    /// <summary>
    /// How long the acquisition may wait for the scope to be granted (every other caller to finish, every other
    /// acquirer to release); null waits until the call's token is cancelled. It never bounds how long the scope is
    /// held. When it passes first, the call throws <see cref="TimeoutException"/>. Must be positive.
    /// </summary>
    public TimeSpan? Timeout { get; init; }
}
