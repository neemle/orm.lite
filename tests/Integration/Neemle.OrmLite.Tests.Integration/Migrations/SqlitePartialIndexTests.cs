using Microsoft.Data.Sqlite;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

// ORML-279 on real SQLite: the filter the builder writes is the index's WHERE, and the engine enforces it.
public sealed class SqlitePartialIndexTests
{
    [Fact(DisplayName = "partial indexes written with the builder are created with their filter, a unique one refuses a duplicate inside it and accepts one outside it, and the revert drops them")]
    public async Task Partial_indexes_on_sqlite()
    {
        using var files = new SqliteFiles();
        var options = new OrmLiteOptions { Provider = "sqlite", Path = files.Path("partial.db") };
        var source = SqliteProviderFactory.Instance.CreateDataSource(options, DbLaneKind.Request);
        var provider = SqliteProviderFactory.Instance.CreateProvider(options);

        await new PartialIndexScenario(
            source,
            provider,
            () => new SqliteConnection("Data Source=" + files.Path("partial.db") + ";Pooling=False"),
            e => e is SqliteException { SqliteErrorCode: 19, SqliteExtendedErrorCode: 2067 },
            "SELECT sql FROM sqlite_master WHERE type = 'index' AND name = '{0}'").RunAsync();
    }
}
