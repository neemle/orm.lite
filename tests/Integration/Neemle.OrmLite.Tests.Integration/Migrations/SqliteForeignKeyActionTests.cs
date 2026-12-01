using Microsoft.Data.Sqlite;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

// ORML-278 on real SQLite: the actions and the columns the builder writes are the ones the table's constraints carry
// after the planner's rebuild, and the engine enforces them.
public sealed class SqliteForeignKeyActionTests
{
    [Fact(DisplayName = "foreign keys written with the builder carry their actions and columns on SQLite, the engine enforces cascade, set null and the two-column key, and the revert drops them")]
    public async Task Foreign_key_actions_on_sqlite()
    {
        using var files = new SqliteFiles();
        var options = new OrmLiteOptions { Provider = "sqlite", Path = files.Path("keys.db") };
        var source = SqliteProviderFactory.Instance.CreateDataSource(options, DbLaneKind.Request);
        var provider = SqliteProviderFactory.Instance.CreateProvider(options);

        await new ForeignKeyActionScenario(
            source,
            provider,
            () => new SqliteConnection("Data Source=" + files.Path("keys.db") + ";Pooling=False"),
            "PRAGMA foreign_keys = ON",
            e => e is SqliteException { SqliteErrorCode: 19, SqliteExtendedErrorCode: 787 }).RunAsync();
    }
}
