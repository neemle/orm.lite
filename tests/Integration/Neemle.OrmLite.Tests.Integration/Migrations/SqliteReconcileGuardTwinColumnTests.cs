// Adapted from the section 803 reviewer repro of the ORML-442 / F2 pass (SqliteReconcile read the guard columns with
// OrdinalIgnoreCase, so a guard naming the twin of a real column passed).
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

public sealed class SqliteReconcileGuardTwinColumnTests
{
    private static NodeList Cols(string column) => NodeList.Of(new Node[] { new ColumnRef(column) });

    private static async Task<long> IndexCountAsync(SqliteFiles files, string guard)
    {
        var options = new OrmLiteOptions { Provider = "sqlite", Path = files.Path("guard_twin.db") };
        var source = SqliteProviderFactory.Instance.CreateDataSource(options, DbLaneKind.Request);
        var provider = SqliteProviderFactory.Instance.CreateProvider(options);
        await MigrationRunner.ApplyAsync(source, provider, [new CreateTable("tw", NodeList.Of(
        [
            new ColumnDef("a", new TypeRef(ColumnType.Int64), false, true),
            new ColumnDef("é", new TypeRef(ColumnType.Text)),
        ]))]);

        await MigrationRunner.ApplyAsync(
            source, provider, [new ReconcileIndex(new CreateIndex("ix_guard", "tw", Cols("a")), Cols(guard))]);

        await using var connection = await source.OpenConnectionAsync();
        return Convert.ToInt64(await SqliteFiles.ScalarAsync(
            connection, "SELECT count(*) FROM sqlite_schema WHERE type = 'index' AND name = 'ix_guard'"));
    }

    [Fact(DisplayName = "SQLite: a reconcile whose guard column is only the twin of a real column creates nothing")]
    public async Task Guard_column_of_a_twin_name_does_not_pass()
    {
        using var files = new SqliteFiles();

        Assert.Equal(0L, await IndexCountAsync(files, "É"));
    }

    [Fact(DisplayName = "SQLite: a reconcile whose guard column the table holds creates the index")]
    public async Task Guard_column_the_table_holds_passes()
    {
        using var files = new SqliteFiles();

        Assert.Equal(1L, await IndexCountAsync(files, "é"));
    }
}
