using System.Data.Common;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// The SQLite hook against a connection that is never opened: the single-writer gate and the unit connection's wait are
// observable, and a begin that cannot succeed is the failure path. The begin that does succeed, against a real file, is
// the Integration tier's.
public sealed class SqliteMigrationUnitTests
{

    [Fact(DisplayName = "SQLite states MigrationTimeouts as Emulated and PostgreSQL as Native")]
    public void The_capability_levels()
    {
        Assert.Equal(Support.Emulated, SqliteProvider.Instance.Capabilities.Of(Capability.MigrationTimeouts));
        Assert.Equal(Support.Native, Postgres.PostgresProvider.Instance.Capabilities.Of(Capability.MigrationTimeouts));
    }
}
