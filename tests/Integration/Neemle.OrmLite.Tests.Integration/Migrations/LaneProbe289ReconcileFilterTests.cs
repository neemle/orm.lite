using System.Data.Common;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Npgsql;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

// Lane probe (ORML-289 review lane, not reviewer-authored): the two reconcile defects the review found for a JSON-key literal
// (SQLite Canonical collapses whitespace, PostgreSQL ExactDefinition replaces every ON <table> USING) are asserted here for a
// plain PARTIAL-INDEX TEXT FILTER value, which needs no JSON-key term, to show whether the defect is already in the parent.
public sealed class LaneProbe289ReconcileFilterTests
{
    private const string Index = "ix_probe_filter";

    private static ReconcileIndexes Reconcile(string value) => new([new ReconcileIndex(
        new CreateIndex(Index, "members", NodeList.Of([new ColumnRef("name")]), false,
            new Where(NodeList.Of([IndexCondition.Of("status", IndexFilterOp.Equal, value).ToNode()]))),
        NodeList.Of([new ColumnRef("name"), new ColumnRef("status")]))]);

    private static CreateTable Members() => new("members",
        [new ColumnDef("name", new TypeRef(ColumnType.Text)), new ColumnDef("status", new TypeRef(ColumnType.Text))]);

    [Fact(DisplayName = "lane probe: a reconcile of a partial index whose text filter value changes only in its spaces replaces the index on SQLite")]
    public async Task Sqlite_filter_value_whitespace()
    {
        using var files = new SqliteFiles();
        var options = new OrmLiteOptions { Provider = "sqlite", Path = files.Path("probe_filter.db") };
        DbDataSource source = SqliteProviderFactory.Instance.CreateDataSource(options, DbLaneKind.Request);
        var provider = SqliteProviderFactory.Instance.CreateProvider(options);
        await MigrationRunner.ApplyAsync(source, provider, [Members()]);
        await MigrationRunner.ApplyAsync(source, provider, [Reconcile("a  b")]);

        await MigrationRunner.ApplyAsync(source, provider, [Reconcile("a b")]);

        await using var connection = await source.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT sql FROM sqlite_master WHERE type = 'index' AND name = '" + Index + "'";
        var definition = (string?)await command.ExecuteScalarAsync();
        Assert.NotNull(definition);
        Assert.Contains("'a b'", definition);
    }

    [SkippableFact(DisplayName = "lane probe: reconciling an unchanged partial index whose text filter value holds a table pattern keeps the same index on PostgreSQL")]
    public async Task Postgres_filter_value_table_pattern()
    {
        await using var server = PostgresServer.Require();
        await using var source = NpgsqlDataSource.Create(await server.CreateDatabaseAsync());
        await MigrationRunner.ApplyAsync(source, PostgresProvider.Instance, [Members()]);
        await MigrationRunner.ApplyAsync(source, PostgresProvider.Instance, [Reconcile("x ON public.members USING y")]);
        var first = await OidAsync(source);
        Assert.NotNull(first);

        await MigrationRunner.ApplyAsync(source, PostgresProvider.Instance, [Reconcile("x ON public.members USING y")]);

        Assert.Equal(first, await OidAsync(source));
    }

    private static async Task<string?> OidAsync(NpgsqlDataSource source)
    {
        await using var connection = await source.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT c.oid::text FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace "
            + "WHERE c.relname = '" + Index + "' AND n.nspname = 'public'";
        return (await command.ExecuteScalarAsync()) as string;
    }
}
