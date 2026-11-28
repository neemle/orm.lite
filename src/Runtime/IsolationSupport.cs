using System.Data;

namespace Neemle.OrmLite;

// The isolation level a caller passes to UnitOfWork.BeginAsync, checked against the provider's capabilities before
// any connection opens. Only a Native level is accepted: an engine that would run another level in its place (an
// upgrade or a substitute) states the capability as None, and the request is refused rather than emulated.
internal static class IsolationSupport
{
    internal static void Require(ISqlProvider provider, IsolationLevel level)
    {
        var capability = CapabilityOf(level);
        if (provider.Capabilities.Of(capability) != Support.Native)
            throw new CapabilityNotSupportedException(provider.Id, "UnitOfWork.BeginAsync(" + level + ")", capability,
                hint: "Choose a level the provider runs as itself, or call BeginAsync(context) for its default.");
    }

    internal static Capability CapabilityOf(IsolationLevel level) => level switch
    {
        IsolationLevel.ReadUncommitted => Capability.IsolationReadUncommitted,
        IsolationLevel.ReadCommitted => Capability.IsolationReadCommitted,
        IsolationLevel.RepeatableRead => Capability.IsolationRepeatableRead,
        IsolationLevel.Serializable => Capability.IsolationSerializable,
        IsolationLevel.Snapshot => Capability.IsolationSnapshot,
        _ => throw new ArgumentOutOfRangeException(nameof(level), level,
            "not an isolation level a transaction can be begun with; call BeginAsync(context) for the provider's default."),
    };
}
