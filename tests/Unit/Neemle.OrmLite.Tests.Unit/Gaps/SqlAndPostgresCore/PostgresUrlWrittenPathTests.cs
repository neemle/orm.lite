using System.Data.Common;
using Neemle.OrmLite.Postgres;

namespace Neemle.OrmLite.Tests.Unit.Gaps.SqlAndPostgresCore;

public sealed class PostgresUrlWrittenPathTests
{
    private static string Refused(string url) =>
        Assert.Throws<InvalidOperationException>(
            () => PostgresProviderFactory.ConnectionStringOf(new OrmLiteOptions { Url = url })).Message;

    [Theory(DisplayName = "an @ that path compression would remove from a cut password is refused without repeating any part")]
    [InlineData("postgres://{0}:12/{1}@db.example/%2E%2E/app")]
    [InlineData("postgres://{0}:12/{1}@db.example/%2e%2e")]
    [InlineData("postgres://{0}:12/{1}@db.example\\..\\app")]
    [InlineData("postgresql://{0}:12/{1}@db.example/../app?sslmode=require")]
    [InlineData("postgres:\\\\{0}:12/{1}@db.example/../app")]
    [InlineData("postgres:/\\{0}:12/{1}@db.example/../app")]
    [InlineData("postgres:\\/{0}:12/{1}@db.example/../app")]
    public void A_compressed_path_hides_no_credential(string template)
    {
        var (user, secret) = (FreshCredential.New(), FreshCredential.New());

        var message = Refused(string.Format(template, user, secret));

        Assert.StartsWith("OrmLite:Url has an @ in its database name;", message, StringComparison.Ordinal);
        Assert.DoesNotContain(user, message, StringComparison.Ordinal);
        Assert.DoesNotContain(secret, message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a backslash does not end the authority: such a URL is no URL at all and is refused whole")]
    public void A_backslash_in_the_authority_is_refused()
    {
        var (user, secret) = (FreshCredential.New(), FreshCredential.New());

        var message = Refused($"postgres://{user}:12\\{secret}@db.example/../app");

        Assert.StartsWith("OrmLite:Url is not a postgres URL:", message, StringComparison.Ordinal);
        Assert.DoesNotContain(secret, message, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "an encoded @ in the database name and a compressed path without an @ are read as before")]
    [InlineData("postgres://h/a%40b", "a@b")]
    [InlineData("postgres://h/x/../app", "app")]
    public void A_path_without_a_written_at_sign_is_read(string url, string database)
    {
        var built = new DbConnectionStringBuilder
        {
            ConnectionString = PostgresProviderFactory.ConnectionStringOf(new OrmLiteOptions { Url = url }),
        };

        Assert.Equal(database, built["Database"]);
        Assert.Equal("h", built["Host"]);
    }

    [Fact(DisplayName = "a URL without an authority names no host and is refused for the missing host")]
    public void A_url_without_an_authority_needs_a_host() =>
        Assert.Equal("provider 'postgres' needs OrmLite:Host (or OrmLite:ConnectionString).", Refused("postgres:app"));
}
