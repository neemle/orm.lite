using System.Data.Common;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Npgsql;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

// ORML-412 S9 on the real engines: a unit that holds a table and an index with no term is refused by name before any
// statement of the unit runs, so the table is absent and no version is recorded. Before, the engine answered the empty
// CREATE INDEX with a syntax error in the middle of the unit.
public sealed class EmptyIndexRefusalTests
{
    private static MigrationContribution[] Units() =>
    [
        MigrationContribution.Of(
            "0001_empty_index",
            Reversibility.Irreversible,
            [
                new CreateTable("made_empty", [new ColumnDef("id", new TypeRef(ColumnType.Int64), false, true)]),
                new CreateIndex("ix_empty", "made_empty", NodeList.Empty),
            ]),
    ];

    private static void AssertRefused(Exception? refusal)
    {
        var error = Assert.IsType<ArgumentException>(refusal);
        Assert.Contains("'ix_empty'", error.Message, StringComparison.Ordinal);
        Assert.Contains("'made_empty'", error.Message, StringComparison.Ordinal);
        Assert.Contains("has no term", error.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "SQLite refuses a unit with an index of no term by name: the table is absent and no version is recorded")]
    public async Task Sqlite_refuses_before_any_statement()
    {
        using var files = new SqliteFiles();
        var options = new OrmLiteOptions { Provider = "sqlite", Path = files.Path("empty_index.db") };
        await using var source = SqliteProviderFactory.Instance.CreateDataSource(options, DbLaneKind.Request);
        var provider = SqliteProviderFactory.Instance.CreateProvider(options);

        var refusal = await Record.ExceptionAsync(() => MigrationRunner.RunAsync(source, provider, Units()));

        AssertRefused(refusal);
        Assert.Equal(0L, await ScalarAsync(source, "SELECT count(*) FROM sqlite_master WHERE type = 'table' AND name = 'made_empty'"));
        Assert.Equal(0L, await ScalarAsync(source,
            "SELECT count(*) FROM sqlite_master WHERE type = 'table' AND name = 'schema_migrations' "
            + "AND (SELECT count(*) FROM schema_migrations) > 0"));
    }

    [SkippableFact(DisplayName = "PostgreSQL refuses a unit with an index of no term by name: the table is absent and no version is recorded")]
    public async Task Postgres_refuses_before_any_statement()
    {
        await using var server = PostgresServer.Require();
        await using var source = NpgsqlDataSource.Create(await server.CreateDatabaseAsync());

        var refusal = await Record.ExceptionAsync(() => MigrationRunner.RunAsync(source, PostgresProvider.Instance, Units()));

        AssertRefused(refusal);
        Assert.Equal(0L, await ScalarAsync(source,
            "SELECT count(*) FROM information_schema.tables WHERE table_schema = 'public' AND table_name = 'made_empty'"));
        Assert.Equal(0L, await ScalarAsync(source,
            "SELECT CASE WHEN to_regclass('public.schema_migrations') IS NULL THEN 0 "
            + "ELSE (SELECT count(*) FROM public.schema_migrations) END"));
    }

    private static async Task<long> ScalarAsync(DbDataSource source, string sql)
    {
        await using var connection = await source.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToInt64(await command.ExecuteScalarAsync());
    }
}
