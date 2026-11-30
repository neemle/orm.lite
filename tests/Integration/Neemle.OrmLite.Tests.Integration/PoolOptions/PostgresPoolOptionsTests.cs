using System.Data.Common;
using Neemle.OrmLite.Tests.Integration.Maintenance;
using Npgsql;

namespace Neemle.OrmLite.Tests.Integration.PoolOptions;

// ORML-275 on a real PostgreSQL. The facts marked PostgresFact need ORMLITE_TEST_POSTGRES (the CI witness list proves they
// ran); the refusals need no server, because every one is thrown before a connection opens.
public sealed class PostgresPoolOptionsTests
{
    private static async Task HoldAsync(DbDataSource source, int count, List<DbConnection> held)
    {
        for (var i = 0; i < count; i++) held.Add(await source.OpenConnectionAsync());
    }

    // The pool is full: one more open waits for a free connection and is given up by the caller's token.
    private static async Task AssertExhaustedAsync(DbDataSource source)
    {
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(1500));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () =>
        {
            await using var extra = await source.OpenConnectionAsync(cts.Token);
        });
    }

    private static async Task<string?> ScalarAsync(DbConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToString(await command.ExecuteScalarAsync(), System.Globalization.CultureInfo.InvariantCulture);
    }

    [PostgresFact(DisplayName = "two option sets with different MaxPoolSize get independent pools of exactly those sizes")]
    public async Task Two_option_sets_have_independent_pools()
    {
        var small = PoolServer.Postgres(o => o.MaxPoolSize = 2);
        var large = PoolServer.Postgres(o => o.MaxPoolSize = 4);
        await using var smallSource = ProviderRegistry.Resolve(small).CreateDataSource(small, DbLaneKind.Request);
        await using var largeSource = ProviderRegistry.Resolve(large).CreateDataSource(large, DbLaneKind.Request);
        var heldSmall = new List<DbConnection>();
        var heldLarge = new List<DbConnection>();
        try
        {
            await HoldAsync(smallSource, 2, heldSmall);
            await AssertExhaustedAsync(smallSource);
            await HoldAsync(largeSource, 4, heldLarge);
            await AssertExhaustedAsync(largeSource);
            // The full small pool did not take a connection from the large one, nor the reverse: freeing one of the
            // small pool admits exactly one more there and leaves the large pool as full as it was.
            await heldSmall[0].DisposeAsync();
            heldSmall.RemoveAt(0);
            await using var again = await smallSource.OpenConnectionAsync();
            await AssertExhaustedAsync(smallSource);
            await AssertExhaustedAsync(largeSource);
        }
        finally
        {
            foreach (var connection in heldSmall.Concat(heldLarge)) await connection.DisposeAsync();
        }
    }

    [PostgresFact(DisplayName = "contexts opened through OrmLite.OpenAsync carry the application name, and the command timeout cuts a slow statement")]
    public async Task A_context_applies_the_session_options()
    {
        var name = "ormlite-pool-" + Guid.NewGuid().ToString("N")[..12];
        var options = PoolServer.Postgres(o =>
        {
            o.ApplicationName = name;
            o.MaxPoolSize = 3;
            o.MinPoolSize = 1;
            o.CommandTimeoutSeconds = 1;
        });
        await using var db = await OrmLite.OpenAsync(options);
        await using var connection = await db.DataSource.OpenConnectionAsync();

        Assert.Equal(name, await ScalarAsync(connection, "SELECT current_setting('application_name')"));
        Assert.Equal("1", await ScalarAsync(connection,
            $"SELECT count(*) FROM pg_stat_activity WHERE application_name = '{name}' AND pid = pg_backend_pid()"));
        var started = DateTime.UtcNow;
        await using var slow = connection.CreateCommand();
        slow.CommandText = "SELECT pg_sleep(8)";
        var failure = await Assert.ThrowsAnyAsync<Exception>(() => slow.ExecuteNonQueryAsync());
        Assert.True(TimeoutIn(failure), failure.ToString());
        Assert.True(DateTime.UtcNow - started < TimeSpan.FromSeconds(6));
    }

    private static bool TimeoutIn(Exception? failure)
    {
        for (; failure is not null; failure = failure.InnerException)
            if (failure is TimeoutException) return true;
        return false;
    }

    [Fact(DisplayName = "settings bound from pairs reach the data source of a postgres context options")]
    public async Task Bound_settings_reach_the_data_source()
    {
        Neemle.OrmLite.Postgres.PostgresProviderFactory.Register();
        var options = OrmLiteOptions.FromSettings(
        [
            new("OrmLite:Provider", "postgres"), new("OrmLite:Host", "127.0.0.1"), new("OrmLite:MaxPoolSize", "6"),
            new("OrmLite:MinPoolSize", "2"), new("OrmLite:ApplicationName", "bound-app"), new("OrmLite:CommandTimeoutSeconds", "12"),
        ]);
        await using var source = ProviderRegistry.Resolve(options).CreateDataSource(options, DbLaneKind.Ops);
        var parsed = new NpgsqlConnectionStringBuilder(source.ConnectionString);

        Assert.Equal(6, parsed.MaxPoolSize);
        Assert.Equal(2, parsed.MinPoolSize);
        Assert.Equal("bound-app", parsed.ApplicationName);
        Assert.Equal(12, parsed.CommandTimeout);
    }

    [Theory(DisplayName = "an invalid value or a doubly set keyword is refused by OrmLite.OpenAsync naming the option, before any connection opens")]
    [InlineData("MaxPoolSize", "0", null)]
    [InlineData("MinPoolSize", "-1", null)]
    [InlineData("CommandTimeoutSeconds", "-1", null)]
    [InlineData("ApplicationName", " ", null)]
    [InlineData("MaxPoolSize", "5", "Maximum Pool Size=7")]
    [InlineData("MinPoolSize", "1", "MinPoolSize=2")]
    [InlineData("ApplicationName", "typed", "Application Name=string")]
    [InlineData("CommandTimeoutSeconds", "9", "Command Timeout=30")]
    public async Task A_refusal_comes_before_any_connection(string option, string value, string? inString)
    {
        var options = PoolServer.Unreachable(o =>
        {
            if (inString is not null) { o.ConnectionString = "Host=127.0.0.1;Port=1;Username=nobody;" + inString; o.Host = null; o.Port = null; o.Username = null; o.Database = null; }
            PoolServer.Set(o, option, value);
        });

        var refused = await Assert.ThrowsAsync<InvalidOperationException>(() => OrmLite.OpenAsync(options));

        Assert.Contains("OrmLite:" + option, refused.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a minimum above the maximum, and pool sizes with pooling off, are refused before any connection opens")]
    public async Task The_pool_shape_is_refused_before_any_connection()
    {
        var order = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            OrmLite.OpenAsync(PoolServer.Unreachable(o => { o.MinPoolSize = 9; o.MaxPoolSize = 3; })));
        var unpooled = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            OrmLite.OpenAsync(PoolServer.Unreachable(o => { o.Pooling = false; o.MaxPoolSize = 3; })));

        Assert.Contains("MinPoolSize", order.Message, StringComparison.Ordinal);
        Assert.Contains("MaxPoolSize", unpooled.Message, StringComparison.Ordinal);
        Assert.Contains("Pooling", unpooled.Message, StringComparison.Ordinal);
    }
}
