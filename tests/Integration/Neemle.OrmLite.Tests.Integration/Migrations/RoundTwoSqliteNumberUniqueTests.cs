// Provenance (ORML-289, FULL, round 2): reviewer-authored, placed unchanged except this header and the using of the Nodes namespace.
using System.Data.Common;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

// Round two, typed values (B), real SQLite: a unique Number-order JSON-key index keeps distinct integers apart, and a Number-order
// index returns the same rows as a scan of the table for the probed values.
public sealed class RoundTwoSqliteNumberUniqueTests
{
    private const string Read = "orm_json_number(orm_json_text(doc, 'size'))";

    private sealed class UniqueNumber : Migration
    {
        public override void Up(MigrationBuilder b) => b
            .CreateTable("docs", t => t.Column("id", ColumnType.Int64, false, true).Column("doc", ColumnType.Json))
            .CreateUniqueIndex("ux_size", "docs", IndexTerm.JsonKeyOf("doc", "size", JsonValueOrder.Number));
    }

    private sealed class NumberIndex : Migration
    {
        public override void Up(MigrationBuilder b) => b
            .CreateTable("docs", t => t.Column("id", ColumnType.Int64, false, true).Column("doc", ColumnType.Json))
            .CreateIndex("ix_num", "docs", IndexTerm.JsonKeyOf("doc", "size", JsonValueOrder.Number));
    }

    private static readonly string[] Values =
    [
        "1e400", "-0", "5", "1.5", "true", "false", "null", "{\"n\":1}", "[1]", "\"1\"", "\"5 \"", "\" 5\"", "\"TRUE\"",
        "9007199254740993", "16", "1", "0", "\"abc\"",
    ];

    [Fact(DisplayName = "a unique Number-order JSON-key index on SQLite accepts two distinct integers beyond 2^53")]
    public async Task Unique_number_index_keeps_distinct_large_integers_apart()
    {
        using var files = new SqliteFiles();
        var options = new OrmLiteOptions { Provider = "sqlite", Path = files.Path("round_two_unique_number.db") };
        await using var source = SqliteProviderFactory.Instance.CreateDataSource(options, DbLaneKind.Request);
        var provider = SqliteProviderFactory.Instance.CreateProvider(options);
        await MigrationRunner.RunAsync(source, provider,
            [MigrationContribution.For<UniqueNumber>("0001_unique_number", Reversibility.Reversible, overridesDown: false)]);

        await ExecuteAsync(source, "INSERT INTO docs (id, doc) VALUES (1, '{\"size\":9007199254740993}')");
        var second = await Record.ExceptionAsync(() =>
            ExecuteAsync(source, "INSERT INTO docs (id, doc) VALUES (2, '{\"size\":9007199254740992}')"));

        Assert.Null(second);
    }

    [Fact(DisplayName = "a Number-order index returns the same counts as a scan of the table for every probed value")]
    public async Task Number_index_agrees_with_a_scan()
    {
        using var files = new SqliteFiles();
        var options = new OrmLiteOptions { Provider = "sqlite", Path = files.Path("round_two_number_scan.db") };
        await using var source = SqliteProviderFactory.Instance.CreateDataSource(options, DbLaneKind.Request);
        var provider = SqliteProviderFactory.Instance.CreateProvider(options);
        await MigrationRunner.RunAsync(source, provider,
            [MigrationContribution.For<NumberIndex>("0001_number_index", Reversibility.Reversible, overridesDown: false)]);
        for (var i = 0; i < Values.Length; i++)
            await ExecuteAsync(source, "INSERT INTO docs (id, doc) VALUES (" + (i + 1) + ", '{\"size\":" + Values[i] + "}')");

        foreach (var probe in new[] { "1", "0", "5", "1.5", "16", "9007199254740992" })
        {
            var indexed = await ScalarAsync(source, "SELECT count(*) FROM docs WHERE " + Read + " = " + probe);
            var scanned = await ScalarAsync(source, "SELECT count(*) FROM docs NOT INDEXED WHERE " + Read + " = " + probe);
            Assert.Equal(scanned, indexed);
        }

        Assert.Contains("ix_num ", await PlanAsync(source, "SELECT id FROM docs WHERE " + Read + " = 1"));
    }

    private static async Task ExecuteAsync(DbDataSource source, string sql)
    {
        await using var connection = await source.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    private static async Task<long> ScalarAsync(DbDataSource source, string sql)
    {
        await using var connection = await source.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToInt64(await command.ExecuteScalarAsync());
    }

    private static async Task<string> PlanAsync(DbDataSource source, string select)
    {
        await using var connection = await source.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "EXPLAIN QUERY PLAN " + select;
        var plan = new System.Text.StringBuilder();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync()) plan.Append(reader.GetValue(3)).Append('\n');
        return plan.ToString();
    }
}
