using System.Data;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration;

// ORML-129: UnitOfWork.BeginAsync(context, level) hands the level to the driver; a level the provider does not run
// natively is refused with CapabilityNotSupportedException before any connection opens.
public sealed class IsolationDataSourceTests
{
    [Fact(DisplayName = "SQLite hands the level to its driver connection and frees the writer gate when it refuses")]
    public async Task Sqlite_hands_the_level_to_its_driver_connection()
    {
        var path = Path.Combine(Path.GetTempPath(), "never-opened-" + Guid.NewGuid().ToString("N") + ".db");
        await using var source = SqliteProviderFactory.Instance.CreateDataSource(
            new OrmLiteOptions { Provider = "sqlite", Path = path }, DbLaneKind.Request);
        await using var connection = source.CreateConnection();

        var refusal = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            SqliteProvider.Instance.BeginTransactionAsync(connection, source, IsolationLevel.Serializable).AsTask());

        Assert.Contains("BeginTransaction", refusal.Message, StringComparison.Ordinal);
        await (await SqliteProvider.Instance.EnterWriteAsync(source).AsTask().WaitAsync(TimeSpan.FromSeconds(5)))!
            .DisposeAsync();
        Assert.Equal(ConnectionState.Closed, connection.State);
        Assert.False(File.Exists(path));
    }
}
