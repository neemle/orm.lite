using System.Data.Common;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Neemle.OrmLite.Tests.Integration.PoolOptions;

namespace Neemle.OrmLite.Tests.Integration.UrlOptions;

// ORML-293 AC4: an unescaped '?' in a user or password makes System.Uri read the rest of the userinfo as the query, and
// the query keys are echoed by the refusals. The query is refused before any key is read when it holds an '@', and a
// key is echoed only when it is a plain name, so no part of a credential reaches a message. Both providers share the code.
public sealed class UrlQueryGuardTests
{
    private static DbDataSource Source(string provider, string url)
    {
        var options = new OrmLiteOptions { Provider = provider, Url = url };
        return provider == "postgres"
            ? PostgresProviderFactory.Instance.CreateDataSource(options, DbLaneKind.Request)
            : SqliteProviderFactory.Instance.CreateDataSource(options, DbLaneKind.Request);
    }

    [Theory(DisplayName = "a query that holds an @ is refused naming OrmLite:Url without echoing any part of it, for a misplaced ? in the password")]
    [InlineData("postgres", "postgres://{user}:12?{password}@host/db")]
    [InlineData("postgres", "postgres://{user}:12?{tail}={password}@host/db")]
    [InlineData("postgres", "postgres://{user}:{password}@{tail}:12?{password}@host/db")]
    [InlineData("sqlite", "sqlite:///tmp/a.db?{tail}={password}@host")]
    [InlineData("sqlite", "sqlite:///tmp/a.db?{password}@host")]
    public void An_at_in_the_query_is_refused_without_an_echo(string provider, string url)
    {
        var refused = Assert.Throws<InvalidOperationException>(() => Source(provider, GeneratedCredentials.Fill(url)));

        Assert.Contains("OrmLite:Url", refused.Message, StringComparison.Ordinal);
        Assert.Contains("%40", refused.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(GeneratedCredentials.Password, refused.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(GeneratedCredentials.Tail, refused.Message, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "an @ in the path is refused naming OrmLite:Url without echoing any part of it, for an unescaped / in a password that starts with port-shaped digits")]
    [InlineData("postgres://{user}:12/{password}@host")]
    [InlineData("postgres://{user}:5432/{password}@host/")]
    [InlineData("postgres://{user}:12/{tail}@host")]
    [InlineData("postgres://{user}:{password}@{tail}:12/{password}@host")]
    public void An_at_in_the_path_is_refused_without_an_echo(string url)
    {
        var refused = Assert.Throws<InvalidOperationException>(() => Source("postgres", GeneratedCredentials.Fill(url)));

        Assert.Contains("OrmLite:Url", refused.Message, StringComparison.Ordinal);
        Assert.Contains("%40", refused.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(GeneratedCredentials.Password, refused.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(GeneratedCredentials.Tail, refused.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "an @ written %40 in the database name is accepted and decoded")]
    public async Task An_escaped_at_in_the_database_name_is_accepted()
    {
        await using var source = Source("postgres", "postgres://db.example/a%40b");

        Assert.Equal("a@b", ConnectionStrings.Read(source, "Database"));
    }

    [Fact(DisplayName = "an @ written %40 in a query value is accepted and decoded")]
    public async Task An_escaped_at_in_a_value_is_accepted()
    {
        await using var source = Source("postgres", "postgres://db.example/app?application_name=a%40b");

        Assert.Equal("a@b", ConnectionStrings.Read(source, "Application Name"));
    }

    [Theory(DisplayName = "a query option that is not a plain name is refused naming OrmLite:Url without being echoed")]
    [InlineData("postgres", "postgres://db.example/app?k%20k=1", "k k")]
    [InlineData("postgres", "postgres://db.example/app?k%2Fk=1", "k/k")]
    [InlineData("postgres", "postgres://db.example/app?p%40ss=1", "p@ss")]
    [InlineData("postgres", "postgres://db.example/app?k%20k", "k k")]
    [InlineData("sqlite", "sqlite:///tmp/a.db?k%20k=1", "k k")]
    [InlineData("sqlite", "sqlite:///tmp/a.db?p%40ss=1", "p@ss")]
    public void A_key_that_is_not_a_plain_name_is_not_echoed(string provider, string url, string key)
    {
        var refused = Assert.Throws<InvalidOperationException>(() => Source(provider, url));

        Assert.Contains("OrmLite:Url", refused.Message, StringComparison.Ordinal);
        Assert.Contains("not a plain name", refused.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(key, refused.Message, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "a key of 65 characters is not a plain name, and one of 64 is, so the refusal of an unmapped option names it")]
    [InlineData("postgres", "postgres://db.example/app?")]
    [InlineData("sqlite", "sqlite:///tmp/a.db?")]
    public void The_longest_plain_name_is_64_characters(string provider, string prefix)
    {
        var longest = new string('k', 64);
        var tooLong = new string('k', 65);

        var named = Assert.Throws<InvalidOperationException>(() => Source(provider, prefix + longest + "=1"));
        var hidden = Assert.Throws<InvalidOperationException>(() => Source(provider, prefix + tooLong + "=1"));

        Assert.Contains($"'{longest}'", named.Message, StringComparison.Ordinal);
        Assert.Contains("not mapped", named.Message, StringComparison.Ordinal);
        Assert.Contains("not a plain name", hidden.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(tooLong, hidden.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a plain name may hold letters, digits, underscore, dot and hyphen, and the refusal of an unmapped option names it")]
    public void A_plain_name_is_named()
    {
        var refused = Assert.Throws<InvalidOperationException>(() => Source("postgres", "postgres://db.example/app?A_b-c.9=1"));

        Assert.Contains("'A_b-c.9'", refused.Message, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "leading and trailing spaces around the URL are ignored")]
    [InlineData("postgres", "  postgres://db.example/app?application_name=trimmed  ", "Application Name", "trimmed")]
    [InlineData("sqlite", "  sqlite:rel.db?cache=shared  ", "Cache", "Shared")]
    public async Task A_url_is_trimmed(string provider, string url, string keyword, string expected)
    {
        await using var source = Source(provider, url);

        Assert.Equal(expected, ConnectionStrings.Read(source, keyword));
    }
}
