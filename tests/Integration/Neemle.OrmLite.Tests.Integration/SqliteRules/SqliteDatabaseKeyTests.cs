using Neemle.OrmLite.Sqlite;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.SqliteRules;

public sealed class SqliteDatabaseKeyTests
{
    [Fact(DisplayName = "a connection made by the data source opens the pinned absolute path, not the raw name")]
    public async Task A_connection_uses_the_pinned_path()
    {
        await using var relative = SqliteProviderFactory.Instance.CreateDataSource(
            new OrmLiteOptions { Provider = "sqlite", ConnectionString = "Data Source=pinned-conn.db" }, DbLaneKind.Request);
        await using var connection = relative.CreateConnection();

        Assert.Equal(Path.GetFullPath("pinned-conn.db"), connection.DataSource);
    }
}
