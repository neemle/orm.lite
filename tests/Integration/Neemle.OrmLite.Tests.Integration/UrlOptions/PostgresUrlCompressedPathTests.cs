using Neemle.OrmLite.Postgres;

namespace Neemle.OrmLite.Tests.Integration.UrlOptions;

public sealed class PostgresUrlCompressedPathTests
{
    private static string Refused(string url) =>
        Assert.Throws<InvalidOperationException>(() => PostgresProviderFactory.Instance.CreateDataSource(
            new OrmLiteOptions { Provider = "postgres", Url = url }, DbLaneKind.Request)).Message;

    [Theory(DisplayName = "a data source is not built from a cut password that path compression would hide")]
    [InlineData("postgres://{user}:12/{password}@db.example/../app")]
    [InlineData("postgres://{user}:12/{password}@db.example/%2E%2E/app")]
    [InlineData("postgres:\\\\{user}:12/{password}@db.example/../app")]
    [InlineData("postgres:/\\{user}:12/{password}@db.example/../app")]
    [InlineData("postgres:\\/{user}:12/{password}@db.example/../app")]
    public void A_compressed_path_hides_no_credential(string template)
    {
        var message = Refused(GeneratedCredentials.Fill(template));

        Assert.StartsWith("OrmLite:Url has an @ in its database name;", message, StringComparison.Ordinal);
        Assert.DoesNotContain(GeneratedCredentials.User, message, StringComparison.Ordinal);
        Assert.DoesNotContain(GeneratedCredentials.Password, message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a data source is not built from a URL without an authority, which names no host")]
    public void A_url_without_an_authority_needs_a_host() =>
        Assert.Equal("provider 'postgres' needs OrmLite:Host (or OrmLite:ConnectionString).", Refused("postgres:app"));
}
