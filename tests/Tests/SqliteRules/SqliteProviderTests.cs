using Neemle.OrmLite.Sqlite;
using Xunit;

namespace Neemle.OrmLite.Tests.SqliteRules;

public sealed class SqliteProviderTests
{
    private static SqliteDataSource Source(string path, int timeoutSeconds = 5, Version? minimum = null) =>
        new(SqliteProviderFactory.ConnectionStringOf(new OrmLiteOptions { Provider = "sqlite", Path = path, BusyTimeoutSeconds = timeoutSeconds }),
            minimum ?? SqliteProvider.MinimumVersion);

    [Fact(DisplayName = "opening a connection checks the engine version, so a floor above the bundled engine refuses at open")]
    public async Task Opening_checks_the_version()
    {
        await using var temp = await TempSqlite.OpenAsync(schema: false);
        await using var tooNew = Source(temp.Path_, minimum: new Version(99, 0, 0));
        await using var current = Source(temp.Path_);

        var refusal = await Assert.ThrowsAsync<NotSupportedException>(async () => await tooNew.OpenConnectionAsync());
        await using var opened = await current.OpenConnectionAsync();

        Assert.Contains("99.0.0", refusal.Message, StringComparison.Ordinal);
        Assert.True(Version.Parse(opened.ServerVersion) >= SqliteProvider.MinimumVersion);
    }
}
