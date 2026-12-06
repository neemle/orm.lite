using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Npgsql;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

// ORML-409 C2 on a real PostgreSQL: the reconcile decides whether an index drifted by comparing the definition the
// server prints for the live index with the one it prints for a probe built from the declaration. Only the exact known
// prefix "CREATE [UNIQUE ]INDEX <name> ON <schema>.<table> USING " is removed, once, from each side, so no text of a
// key, a filter literal, an index name or a table name can be taken for it.
public sealed class PostgresReconcileCompareTests
{
    private const string Docs = "docs";

    private static ReconcileIndexes Reconcile(string index, string table, string key, bool unique = false) => new([
        new ReconcileIndex(
            new CreateIndex(index, table, NodeList.Of([IndexTerm.JsonKeyOf("doc", key).ToNode()]), unique),
            NodeList.Of([new ColumnRef("doc")]))]);

    private static async Task<NpgsqlDataSource> DatabaseAsync(PostgresServer server, string table)
    {
        var source = NpgsqlDataSource.Create(await server.CreateDatabaseAsync());
        await MigrationRunner.ApplyAsync(source, PostgresProvider.Instance,
            [new CreateTable(table, [new ColumnDef("doc", new TypeRef(ColumnType.Json))])]);
        return source;
    }

    private static Task ApplyAsync(NpgsqlDataSource source, ReconcileIndexes reconcile) =>
        MigrationRunner.ApplyAsync(source, PostgresProvider.Instance, [reconcile]);

    private static async Task<string?> QueryAsync(NpgsqlDataSource source, string sql, string index)
    {
        await using var connection = await source.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.Parameters.AddWithValue("name", index);
        return (await command.ExecuteScalarAsync())?.ToString();
    }

    private static Task<string?> OidAsync(NpgsqlDataSource source, string index) => QueryAsync(
        source,
        "SELECT c.oid::text FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace "
        + "WHERE c.relname = @name AND n.nspname = 'public'",
        index);

    private static Task<string?> DefinitionAsync(NpgsqlDataSource source, string index) =>
        QueryAsync(source, "SELECT indexdef FROM pg_indexes WHERE indexname = @name", index);

    private static async Task AssertKeptAsync(string table, string index, string key, bool unique = false)
    {
        await using var server = PostgresServer.Require();
        await using var source = await DatabaseAsync(server, table);
        await ApplyAsync(source, Reconcile(index, table, key, unique));
        var first = await OidAsync(source, index);
        Assert.NotNull(first);

        await ApplyAsync(source, Reconcile(index, table, key, unique));

        Assert.Equal(first, await OidAsync(source, index));
    }

    [SkippableFact(DisplayName = "an unchanged index on a table whose quoted name holds a space is kept")]
    public Task A_table_name_with_a_space_keeps_its_index() => AssertKeptAsync("my docs", "ix_space_table", "k");

    [SkippableFact(DisplayName = "an unchanged index with an ordinary key is kept")]
    public Task An_ordinary_key_keeps_its_index() => AssertKeptAsync(Docs, "ix_plain_key", "k");

    [SkippableFact(DisplayName = "an unchanged unique index is kept")]
    public Task An_unchanged_unique_index_is_kept() => AssertKeptAsync(Docs, "ix_unique_kept", "k", true);

    [SkippableFact(DisplayName = "an unchanged index whose name holds ON <table> USING is kept")]
    public Task An_index_name_with_a_table_pattern_keeps_its_index() =>
        AssertKeptAsync(Docs, "ix a ON b USING c", "k");

    [SkippableFact(DisplayName = "an unchanged index whose key holds a table pattern, on a spaced table name, is kept")]
    public Task A_key_with_a_table_pattern_on_a_spaced_table_keeps_its_index() =>
        AssertKeptAsync("my docs", "ix_pattern_space", "x ON public.\"my docs\" USING y");

    [SkippableFact(DisplayName = "a key that differs only after a table pattern replaces the index")]
    public async Task A_key_that_differs_after_a_table_pattern_replaces_the_index()
    {
        await using var server = PostgresServer.Require();
        await using var source = await DatabaseAsync(server, Docs);
        await ApplyAsync(source, Reconcile("ix_pattern_drift", Docs, "x ON public.docs USING y"));
        var first = await OidAsync(source, "ix_pattern_drift");

        await ApplyAsync(source, Reconcile("ix_pattern_drift", Docs, "x ON public.docs USING z"));

        Assert.NotEqual(first, await OidAsync(source, "ix_pattern_drift"));
        Assert.Contains("USING z", await DefinitionAsync(source, "ix_pattern_drift"));
    }

    [SkippableTheory(DisplayName = "a declaration whose uniqueness changed replaces the index")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_changed_uniqueness_replaces_the_index(bool unique)
    {
        await using var server = PostgresServer.Require();
        await using var source = await DatabaseAsync(server, Docs);
        await ApplyAsync(source, Reconcile("ix_flip", Docs, "k", !unique));
        var first = await OidAsync(source, "ix_flip");

        await ApplyAsync(source, Reconcile("ix_flip", Docs, "k", unique));

        Assert.NotEqual(first, await OidAsync(source, "ix_flip"));
        var definition = await DefinitionAsync(source, "ix_flip");
        Assert.Equal(unique, definition!.StartsWith("CREATE UNIQUE INDEX", StringComparison.Ordinal));
    }
}
