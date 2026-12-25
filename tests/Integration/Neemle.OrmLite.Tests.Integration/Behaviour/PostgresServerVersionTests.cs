using System.Reflection;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Tests.Behaviour;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.Behaviour;

// ORML-31 (B47): an older server is refused when the provider starts, by name, instead of failing at the first
// JSON comparison with "function pg_input_is_valid does not exist".
public sealed class PostgresServerVersionTests(PostgresFixture fixture) : IClassFixture<PostgresFixture>
{
    [SkippableFact(DisplayName = "the provider reads the version of the real test server when it starts and "
        + "accepts it")]
    public async Task The_start_up_check_accepts_the_test_server()
    {
        fixture.RequireAvailable();
        var factory = PostgresProviderFactory.Instance;
        await using var source = factory.CreateDataSource(fixture.NewOptions(), DbLaneKind.Background);

        await factory.InitializeAsync(fixture.NewOptions(), source, CancellationToken.None);

        await using var connection = await source.OpenConnectionAsync();
        await (Task)typeof(PostgresProviderFactory).Assembly.GetType("Neemle.OrmLite.Postgres.PostgresServerVersion", true)!
            .GetMethod("RequireAsync", BindingFlags.Static | BindingFlags.NonPublic)!
            .Invoke(null, [connection, CancellationToken.None])!;
    }
}
