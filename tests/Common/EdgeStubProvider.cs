using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests;

internal sealed class EdgeStubProvider : ISqlProvider
{
    internal const string StubId = "aa_edge_stub";

    public string Id => StubId;

    public CapabilitySet Capabilities { get; } = TestCapabilities.All(Support.Native);

    public ISerializer CreateSerializer() => SqliteProvider.Instance.CreateSerializer();

    internal static EdgeStubProvider Registered()
    {
        var stub = new EdgeStubProvider();
        ProviderRegistry.Register(stub);
        return stub;
    }
}
