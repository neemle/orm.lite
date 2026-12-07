using System.Globalization;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

// ORML-399 (delta R2-6, finding L5 of ORML-282) on real SQLite: a hand-built AlterColumn whose default is a BareLit
// that is not a plain finite number is refused by the runner before it changes anything, so the table keeps its text
// and the version is not recorded; a plain finite number runs. The refusal is made by validation, not by the engine.
public sealed class AlterColumnBareDefaultRunnerTests
{
    private const string TableSql = "SELECT sql FROM sqlite_master WHERE name = 'items'";

    private static string History(string version) =>
        "SELECT count(*) FROM schema_migrations WHERE version = '" + version + "'";

    private static MigrationContribution Of(string version, params Node[] nodes) =>
        MigrationContribution.Of(version, Reversibility.Irreversible, nodes);

    private static async Task<string> ReadAsync(System.Data.Common.DbDataSource source, string sql)
    {
        await using var connection = source.CreateConnection();
        await connection.OpenAsync();
        return Convert.ToString(await SqliteFiles.ScalarAsync(connection, sql), CultureInfo.InvariantCulture) ?? "";
    }

    [Theory(DisplayName = "SQLite: a BareLit default that is not a plain finite number is refused before any "
        + "statement, the table and the history are unchanged, and 1.5 runs")]
    [InlineData("NaN")]
    [InlineData("Infinity")]
    [InlineData("1e400")]
    [InlineData("1\0")]
    [InlineData("1\0\0")]
    public async Task Refused_before_any_statement(string text)
    {
        using var files = new SqliteFiles();
        var options = new OrmLiteOptions { Provider = "sqlite", Path = files.Path("bare.db") };
        await using var source = SqliteProviderFactory.Instance.CreateDataSource(options, DbLaneKind.Request);
        var provider = SqliteProviderFactory.Instance.CreateProvider(options);
        var create = Of(
            "9001_create",
            new CreateTable("items", [
                new ColumnDef("id", new TypeRef(ColumnType.Int64), false, true),
                new ColumnDef("score", new TypeRef(ColumnType.Double), true),
            ]));
        await MigrationRunner.RunAsync(source, provider, [create]);
        var before = await ReadAsync(source, TableSql);

        var bad = Of(
            "9002_bad",
            new AlterColumn("items", "score", Default: new BareLit(text)));
        var refusal = await Record.ExceptionAsync(() => MigrationRunner.RunAsync(source, provider, [create, bad]));

        var refused = Assert.IsType<InvalidOperationException>(refusal);
        Assert.Contains("column 'score' of table 'items'", refused.Message, StringComparison.Ordinal);
        Assert.Contains("not a plain finite number", refused.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(text, refused.Message, StringComparison.Ordinal);
        Assert.Equal(before, await ReadAsync(source, TableSql));
        Assert.Equal("0", await ReadAsync(source, History("9002_bad")));
        Assert.Equal("1", await ReadAsync(source, "SELECT count(*) FROM schema_migrations"));

        var control = Of("9003_good", new AlterColumn("items", "score", Default: new BareLit("1.5")));
        await MigrationRunner.RunAsync(source, provider, [create, control]);

        Assert.Contains("DEFAULT 1.5", await ReadAsync(source, TableSql), StringComparison.Ordinal);
        Assert.Equal("1", await ReadAsync(source, History("9003_good")));
    }
}
