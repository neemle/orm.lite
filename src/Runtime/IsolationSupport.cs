using System.Data;

namespace Neemle.OrmLite;

// The isolation level a caller passes to UnitOfWork.BeginAsync, checked against the provider before any connection
// opens. A provider that states Capability.TransactionIsolation as None lets no level be chosen. The levels the engine
// runs as themselves are the provider's IsolationLevels (empty when it lets no level be chosen); a level an engine
// would run as another level (an upgrade or a substitute) is not in that list, and the request is refused with
// Capability.TransactionIsolation rather than emulated.
internal static class IsolationSupport
{
    private static readonly IsolationLevel[] Levels =
    [
        IsolationLevel.ReadUncommitted, IsolationLevel.ReadCommitted, IsolationLevel.RepeatableRead,
        IsolationLevel.Serializable, IsolationLevel.Snapshot,
    ];

    internal static void Require(ISqlProvider provider, IsolationLevel level)
    {
        if (provider.Capabilities.Of(Capability.TransactionIsolation) == Support.None)
            throw new CapabilityNotSupportedException(provider.Id, "UnitOfWork.BeginAsync(" + level + ")",
                Capability.TransactionIsolation, hint: "Call BeginAsync(context) for its default.");
        if (!Levels.Contains(level))
            throw new ArgumentOutOfRangeException(nameof(level), level,
                "not an isolation level a transaction can be begun with; call BeginAsync(context) for the provider's default.");
        if (!provider.IsolationLevels.Contains(level))
            throw new CapabilityNotSupportedException(provider.Id, "UnitOfWork.BeginAsync(" + level + ")",
                Capability.TransactionIsolation,
                hint: "The levels it runs as themselves: " + string.Join(", ", provider.IsolationLevels)
                    + ". Choose one of those, or call BeginAsync(context) for its default.");
    }
}
