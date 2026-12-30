using Neemle.OrmLite.Tests.Integration.Maintenance;
using Neemle.OrmLite.Tests.Integration.PoolOptions;
using Npgsql;

namespace Neemle.OrmLite.Tests.Integration.UrlOptions;

// ORML-293 on a real PostgreSQL: the URL is what connects, and the server reports what the URL asked for. The facts
// marked PostgresFact need ORMLITE_TEST_POSTGRES; the refusals need no server (every one is thrown before a connection).
public sealed class PostgresUrlTests
{
    static PostgresUrlTests() => Neemle.OrmLite.Postgres.PostgresProviderFactory.Register();

    private static NpgsqlConnectionStringBuilder Server => new(Environment.GetEnvironmentVariable(PoolServer.Variable));

    private static string Url(string user, string query, string? password = null)
    {
        var server = Server;
        var credentials = Uri.EscapeDataString(user) + (password is null ? "" : ":" + Uri.EscapeDataString(password));
        var database = Uri.EscapeDataString(server.Database ?? server.Username!);
        return $"postgres://{credentials}@{server.Host}:{server.Port}/{database}" + (query.Length == 0 ? "" : "?" + query);
    }

    private static async Task<string?> ScalarAsync(OrmContext db, string sql)
    {
        await using var connection = await db.DataSource.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToString(await command.ExecuteScalarAsync(), System.Globalization.CultureInfo.InvariantCulture);
    }

    private static OrmLiteOptions Options(string url) => new() { Provider = "postgres", Url = url };

    [PostgresFact(DisplayName = "OrmLite.OpenAsync connects through a postgres URL and the server reports its options")]
    public async Task A_url_connects()
    {
        var name = "ormlite-url-" + Guid.NewGuid().ToString("N")[..10];
        var url = Url(Server.Username!, $"application_name={name}&schema=tenant_a&sslmode=disable&max_pool_size=3&min_pool_size=1&command_timeout=2");
        await using var db = await OrmLite.OpenAsync(Options(url));

        Assert.Equal(Server.Username, await ScalarAsync(db, "SELECT current_user"));
        Assert.Equal(name, await ScalarAsync(db, "SELECT current_setting('application_name')"));
        Assert.Equal("tenant_a", await ScalarAsync(db, "SELECT current_setting('search_path')"));
        Assert.Equal("false", await ScalarAsync(db, "SELECT ssl FROM pg_stat_ssl WHERE pid = pg_backend_pid()"), ignoreCase: true);
        var started = DateTime.UtcNow;
        await Assert.ThrowsAnyAsync<Exception>(() => ScalarAsync(db, "SELECT pg_sleep(8)"));
        Assert.True(DateTime.UtcNow - started < TimeSpan.FromSeconds(6));
    }

    [PostgresFact(DisplayName = "sslmode of the URL is honoured: require either encrypts the connection or fails, never falls back to plain")]
    public async Task The_sslmode_is_honoured()
    {
        try
        {
            await using var db = await OrmLite.OpenAsync(Options(Url(Server.Username!, "sslmode=require")));
            Assert.Equal("true", await ScalarAsync(db, "SELECT ssl FROM pg_stat_ssl WHERE pid = pg_backend_pid()"), ignoreCase: true);
        }
        catch (NpgsqlException)
        {
            // The server offers no TLS, and require refused the plain connection.
        }
    }

    [PostgresFact(DisplayName = "a percent-encoded user and password of the URL are decoded before they reach the server")]
    public async Task The_credentials_are_decoded()
    {
        var half = Guid.NewGuid().ToString("N")[..8];
        var role = half + " " + half + "@";
        var password = half + "@" + half + ":" + half + "/" + half + "%";
        await using var admin = new NpgsqlConnection(Environment.GetEnvironmentVariable(PoolServer.Variable));
        await admin.OpenAsync();
        await Exec(admin, $"CREATE ROLE \"{role}\" LOGIN PASSWORD '{password}'");
        try
        {
            await using var db = await OrmLite.OpenAsync(Options(Url(role, "", password)));

            Assert.Equal(role, await ScalarAsync(db, "SELECT current_user"));
        }
        finally
        {
            NpgsqlConnection.ClearAllPools();
            await Exec(admin, $"DROP ROLE IF EXISTS \"{role}\"");
        }
    }

    private static async Task Exec(NpgsqlConnection connection, string sql)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    [Theory(DisplayName = "OrmLite.OpenAsync refuses a bad postgres URL naming OrmLite:Url before any connection, and shows no password")]
    [InlineData("mysql://{user}:{password}%2F{tail}@127.0.0.1:1/app", null)]
    [InlineData("not a url {password}", null)]
    [InlineData("postgres://{user}:{password}%2F{tail}@127.0.0.1:1/app#frag", null)]
    [InlineData("postgres://{user}:{password}%2F{tail}@127.0.0.1:1/a/b", null)]
    [InlineData("postgres://{user}:{password}%2F{tail}@127.0.0.1:1/app?foo=1", "foo")]
    [InlineData("postgres://{user}:{password}%2F{tail}@127.0.0.1:1/app?=1", null)]
    [InlineData("postgres://{user}:{password}%2F{tail}@127.0.0.1:1/app?sslmode", "sslmode")]
    [InlineData("postgres://{user}:{password}%2F{tail}@127.0.0.1:1/app?sslmode=require&sslmode=prefer", "sslmode")]
    [InlineData("postgres://{user}:{password}%2F{tail}@127.0.0.1:1/app?sslmode=sometimes", "sslmode")]
    [InlineData("postgres://{user}:{password}%2F{tail}@127.0.0.1:1/app?max_pool_size=0", "max_pool_size")]
    [InlineData("postgres://{user}:{password}%2F{tail}@127.0.0.1:1/app?min_pool_size=-1", "min_pool_size")]
    [InlineData("postgres://{user}:{password}%2F{tail}@127.0.0.1:1/app?command_timeout=soon", "command_timeout")]
    public async Task A_bad_url_is_refused(string url, string? key)
    {
        var refused = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            OrmLite.OpenAsync(new OrmLiteOptions { Provider = "postgres", Url = GeneratedCredentials.Fill(url) }));

        Assert.Contains("OrmLite:Url", refused.Message, StringComparison.Ordinal);
        if (key is not null) Assert.Contains($"'{key}'", refused.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(GeneratedCredentials.Password, refused.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a Url beside a ConnectionString or a discrete option, or a typed option the URL carries, is refused by name")]
    public async Task Conflicting_settings_are_refused()
    {
        var url = GeneratedCredentials.Fill("postgres://{user}:{password}%2F{tail}@127.0.0.1:1/app");
        var withHost = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            OrmLite.OpenAsync(new OrmLiteOptions { Provider = "postgres", Url = url, Host = "other" }));
        var withString = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            OrmLite.OpenAsync(new OrmLiteOptions { Provider = "postgres", Url = url, ConnectionString = "Host=other" }));
        var typed = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            OrmLite.OpenAsync(new OrmLiteOptions { Provider = "postgres", Url = url + "?application_name=x", ApplicationName = "y" }));
        var order = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            OrmLite.OpenAsync(new OrmLiteOptions { Provider = "postgres", Url = url + "?min_pool_size=5&max_pool_size=2" }));
        var unpooled = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            OrmLite.OpenAsync(new OrmLiteOptions { Provider = "postgres", Url = url + "?max_pool_size=2", Pooling = false }));

        Assert.Contains("OrmLite:Host", withHost.Message, StringComparison.Ordinal);
        Assert.Contains("OrmLite:ConnectionString", withString.Message, StringComparison.Ordinal);
        Assert.Contains("OrmLite:ApplicationName", typed.Message, StringComparison.Ordinal);
        Assert.Contains("MinPoolSize", order.Message, StringComparison.Ordinal);
        Assert.Contains("Pooling", unpooled.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(GeneratedCredentials.Password, withHost.Message + withString.Message + typed.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "OrmLite.OpenAsync refuses a URL whose misplaced ? turns the password into the query, and a key that is not a plain name, without echoing either")]
    public async Task A_password_in_the_query_is_not_echoed()
    {
        var shifted = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            OrmLite.OpenAsync(Options(GeneratedCredentials.Fill("postgres://{user}:12?{password}@127.0.0.1:1/db"))));
        var named = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            OrmLite.OpenAsync(Options(GeneratedCredentials.Fill("postgres://{user}:12?{password}={tail}@127.0.0.1:1/db"))));
        var keyed = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            OrmLite.OpenAsync(Options(GeneratedCredentials.Fill("postgres://{user}:{tail}@127.0.0.1:1/db?{password}%20x=1"))));

        Assert.Contains("OrmLite:Url", shifted.Message, StringComparison.Ordinal);
        Assert.Contains("OrmLite:Url", named.Message, StringComparison.Ordinal);
        Assert.Contains("OrmLite:Url", keyed.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(GeneratedCredentials.Password, shifted.Message + named.Message + keyed.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "OrmLite.OpenAsync refuses a URL whose unescaped / in the password turns its tail into the database name, before any connection and without echoing it")]
    public async Task A_password_tail_in_the_path_is_not_echoed()
    {
        var refused = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            OrmLite.OpenAsync(Options(GeneratedCredentials.Fill("postgres://{user}:12/{password}@host"))));

        Assert.Contains("OrmLite:Url", refused.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(GeneratedCredentials.Password, refused.Message, StringComparison.Ordinal);
    }
}
