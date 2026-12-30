using Neemle.OrmLite.Sqlite;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.Registry;

public sealed class SqliteProviderRegistryEdgeTests
{
    private const string StubId = "aa_edge_stub";

    private sealed class StubProvider : ISqlProvider
    {
        public string Id => StubId;

        public CapabilitySet Capabilities { get; } = TestCapabilities.All(Support.Native);

        public ISerializer CreateSerializer() => SqliteProvider.Instance.CreateSerializer();
    }

    private static StubProvider Registered()
    {
        var stub = new StubProvider();
        ProviderRegistry.Register(stub);
        return stub;
    }

    [Fact(DisplayName = "Find trims the id and matches it without regard to case, as Resolve does")]
    public void Find_is_as_forgiving_as_resolve()
    {
        var stub = Registered();
        // The registry is process-wide static state and this assembly registers only PostgreSQL at load; SQLite
        // is registered by whichever test class constructs first, so register it here and do not rely on that.
        SqliteProviderFactory.Register();

        Assert.Same(stub, ProviderRegistry.Find("  " + StubId.ToUpperInvariant() + " "));
        Assert.Same(stub, ProviderRegistry.Require(" " + StubId));
        Assert.Contains(SqliteProviderFactory.Instance.Id, ProviderRegistry.Installed);
        Assert.Equal(SqliteProvider.Instance.Id, ProviderRegistry.Find(" SQLite ")!.Id);
        Assert.Null(ProviderRegistry.Find("   "));
    }
}
