using Neemle.OrmLite;

namespace OrmLiteDemo;

internal sealed class CappedProvider(ISqlProvider inner) : ISqlProvider
{
    public string Id => "capped-" + inner.Id;

    public CapabilitySet Capabilities => inner.Capabilities;

    public ISerializer CreateSerializer() => new CappedSerializer();
}
