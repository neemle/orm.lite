using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.Packaging;

public sealed class ProviderPackagingTests
{
    public static TheoryData<string, Type> Providers => new()
    {
        { "postgres", typeof(PostgresProviderFactory) },
        { "sqlite", typeof(SqliteProviderFactory) },
    };

    [Theory(DisplayName = "the factory the build emits a call for has a public static Register that makes the provider resolvable")]
    [MemberData(nameof(Providers))]
    public void The_emitted_call_registers_the_provider(string id, Type factory)
    {
        Action emitted = id == "sqlite" ? SqliteProviderFactory.Register : PostgresProviderFactory.Register;
        var register = factory.GetMethod("Register", Type.EmptyTypes);

        Assert.NotNull(register);
        Assert.Equal(emitted.Method, register);
        Assert.True(register!.IsStatic && register.IsPublic);
        register.Invoke(null, null);
        register.Invoke(null, null);
        Assert.Equal(id, ProviderRegistry.Require(id).Id);
        Assert.Contains(id, ProviderRegistry.Installed);
    }
}
