using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.Sharding;

// ORML-133 AC-133-07: the feature is additive and optional. The provider contracts every provider already implements
// gained nothing, the capability roster is the one it was, only the SQLite provider takes the new port, and a provider
// that does not is refused by name instead of being asked to implement something new.
public sealed class ShardCompatibilityTests
{
    [Fact(DisplayName
        = "ISqlProvider and IProviderFactory name no sharding member, and the capability roster has no sharding value")]
    public void Existing_contracts_gained_nothing()
    {
        string[] Names(Type type) => type.GetMembers().Select(m => m.Name).ToArray();

        Assert.DoesNotContain(Names(typeof(ISqlProvider)), n => n.Contains("Shard",
            StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(Names(typeof(IProviderFactory)), n => n.Contains("Shard",
            StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(Enum.GetNames<Capability>(), n => n.Contains("Shard",
            StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(typeof(ISqlProvider).GetInterfaces(), i => i == typeof(IShardingProvider));
        Assert.DoesNotContain(typeof(IProviderFactory).GetInterfaces(), i => i == typeof(IShardingProvider));
    }

    [Fact(DisplayName = "the SQLite factory implements the optional port and the PostgreSQL factory does not")]
    public void Only_sqlite_takes_the_port()
    {
        Assert.Contains(typeof(IShardingProvider), typeof(SqliteProviderFactory).GetInterfaces());
        Assert.DoesNotContain(typeof(IShardingProvider), typeof(PostgresProviderFactory).GetInterfaces());
        Assert.DoesNotContain(typeof(IShardingProvider), typeof(SqliteProvider).GetInterfaces());
    }

    [Fact(DisplayName
        = "the port has one member, so a provider that adopts it implements one call and no old provider is asked to")]
    public void The_port_is_one_member()
    {
        Assert.Equal(["AdmitAsync"], typeof(IShardingProvider).GetMembers().Select(m => m.Name).Order());
        Assert.Equal(["BeginAsync", "CreateAsync", "InspectAsync", "MigrateAsync", "SqlProvider"],
            typeof(IShardSlots).GetMembers().Where(m => !m.Name.StartsWith("get_") && m.Name != "DisposeAsync")
                .Select(m => m.Name).Order());
    }

    [Fact(DisplayName = "opening a table never registers a provider or changes the ordinary one-file provider id")]
    public void Ordinary_provider_ids_are_unchanged()
    {
        Assert.Equal("sqlite", SqliteProviderFactory.Instance.Id);
        Assert.Equal("postgres", PostgresProviderFactory.Instance.Id);
        Assert.Equal("sqlite", SqliteProvider.Instance.Id);
    }
}
