using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.Fakes;

// A provider that has no schema-diff support at all.
internal sealed class NoDiffProvider : ISqlProvider
{
    public string Id => "plain";

    public CapabilitySet Capabilities => TestCapabilities.All(Support.Native);

    public ISerializer CreateSerializer() => SqliteProvider.Instance.CreateSerializer();
}
