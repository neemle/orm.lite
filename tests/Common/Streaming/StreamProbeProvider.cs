using Neemle.OrmLite.Postgres;

namespace Neemle.OrmLite.Tests.Streaming;

internal sealed class StreamProbeProvider : ISqlProvider
{
    public string Id => PostgresProvider.Instance.Id;
    public CapabilitySet Capabilities => PostgresProvider.Instance.Capabilities;
    public ISerializer CreateSerializer() => PostgresProvider.Instance.CreateSerializer();
}
