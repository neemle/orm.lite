using Neemle.OrmLite.Sqlite;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration;

// ORML-154: the WAL switch at initialization runs on a connection outside the pool; ordinary leases keep the pool.
public sealed class SqliteWalInitDataSourceTests
{
    [Fact(DisplayName = "the WAL switch opens its connection with Pooling=False and leaves the source's connection string as it was")]
    public async Task The_switch_runs_unpooled()
    {
        var given = "Data Source=" + Path.Combine(Path.GetTempPath(), "never-opened.db") + ";Pooling=True";
        var source = new DriverSource(given);

        await SqliteProviderFactory.Instance.InitializeAsync(new OrmLiteOptions(), source, CancellationToken.None);

        var opened = Assert.Single(source.Log.ConnectionStrings);
        Assert.Contains("Pooling=False", opened, StringComparison.Ordinal);
        Assert.Equal("PRAGMA journal_mode = WAL", Assert.Single(source.Log.Commands));
        Assert.Equal(given, source.ConnectionString);
    }

    [Fact(DisplayName = "a source with no database file opens no connection at initialization")]
    public async Task No_file_no_switch()
    {
        var source = new DriverSource("");

        await SqliteProviderFactory.Instance.InitializeAsync(new OrmLiteOptions(), source, CancellationToken.None);

        Assert.Equal(0, source.Log.Created);
    }
}
