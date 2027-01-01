using Neemle.OrmLite.Postgres;

namespace Neemle.OrmLite.Tests.Integration.UrlOptions;

public sealed class PostgresUrlEmbeddedNulTests
{
    [Theory(DisplayName = "a data source is not built from a URL number that ends in an encoded NUL")]
    [InlineData("max_pool_size", 1)]
    [InlineData("command_timeout", 0)]
    public void A_number_with_an_embedded_nul_is_refused(string key, int floor)
    {
        var options = new OrmLiteOptions { Provider = "postgres", Url = $"postgres://db.example/app?{key}=9%00" };

        var refusal = Assert.Throws<InvalidOperationException>(
            () => PostgresProviderFactory.Instance.CreateDataSource(options, DbLaneKind.Request));

        Assert.Equal($"OrmLite:Url query option '{key}' is not a whole number of at least {floor}.", refusal.Message);
    }
}
