using Neemle.OrmLite.Sqlite;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Maintenance;

// D15.3: the provider renders its own command from descriptors only, with its own quoting.
public sealed class ProviderRenderTests
{
    private static IMaintenanceProvider Sqlite => SqliteProvider.Instance;

    [Fact(DisplayName = "SQLite renders a TRUNCATE checkpoint")]
    public void Sqlite_checkpoint()
    {
        Assert.Equal("PRAGMA wal_checkpoint(TRUNCATE)", Sqlite.RenderCheckpoint());
    }
}
