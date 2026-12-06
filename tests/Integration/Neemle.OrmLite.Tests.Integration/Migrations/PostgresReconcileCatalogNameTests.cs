// Provenance (ORML-409, section 803 FULL, round 1): written for the finding F11-O2 (the prefix quotes pg_temp as the
// session does); placed with the fix of the same commit.
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Npgsql;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

// ORML-409 C2 (section 803 FULL, F11): the PostgreSQL reconcile removes the prefix "CREATE [UNIQUE ]INDEX <name> ON
// <schema>.<table> USING " from the live and the probe definition. The server quotes every identifier of that prefix
// the way the session quotes it: with quote_all_identifiers on (a session, role or database setting, which pg_dump
// sets for its own session) it prints "pg_temp" with quotes, as it prints every other identifier. A prefix that is
// built with the unquoted text pg_temp never matches the probe definition there, the definitions are compared whole
// and an unchanged index is dropped and created again on every run.
public sealed class PostgresReconcileCatalogNameTests
{
    private const string Docs = "docs";

    private static ReconcileIndexes Reconcile(string index, string key, bool unique = false) => new([
        new ReconcileIndex(
            new CreateIndex(index, Docs, NodeList.Of([IndexTerm.JsonKeyOf("doc", key).ToNode()]), unique),
            NodeList.Of([new ColumnRef("doc")]))]);

    private static async Task<NpgsqlDataSource> DatabaseAsync(PostgresServer server, bool quoteEveryIdentifier)
    {
        var connection = new NpgsqlConnectionStringBuilder(await server.CreateDatabaseAsync());
        if (quoteEveryIdentifier) connection.Options = "-c quote_all_identifiers=on";
        var source = NpgsqlDataSource.Create(connection.ConnectionString);
        await MigrationRunner.ApplyAsync(source, PostgresProvider.Instance,
            [new CreateTable(Docs, [new ColumnDef("doc", new TypeRef(ColumnType.Json))])]);
        return source;
    }

    private static Task ApplyAsync(NpgsqlDataSource source, ReconcileIndexes reconcile) =>
        MigrationRunner.ApplyAsync(source, PostgresProvider.Instance, [reconcile]);

    private static async Task<string?> OidAsync(NpgsqlDataSource source, string index)
    {
        await using var connection = await source.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT c.oid::text FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace "
            + "WHERE c.relname = @name AND n.nspname = 'public'";
        command.Parameters.AddWithValue("name", index);
        return (await command.ExecuteScalarAsync())?.ToString();
    }

    private static async Task AssertKeptAsync(string index, bool quoteEveryIdentifier, bool unique = false)
    {
        await using var server = PostgresServer.Require();
        await using var source = await DatabaseAsync(server, quoteEveryIdentifier);
        await ApplyAsync(source, Reconcile(index, "k", unique));
        var first = await OidAsync(source, index);
        Assert.NotNull(first);

        await ApplyAsync(source, Reconcile(index, "k", unique));

        Assert.Equal(first, await OidAsync(source, index));
    }

    private static async Task AssertReplacedAsync(string index, bool quoteEveryIdentifier)
    {
        await using var server = PostgresServer.Require();
        await using var source = await DatabaseAsync(server, quoteEveryIdentifier);
        await ApplyAsync(source, Reconcile(index, "k"));
        var first = await OidAsync(source, index);
        Assert.NotNull(first);

        await ApplyAsync(source, Reconcile(index, "other"));

        Assert.NotEqual(first, await OidAsync(source, index));
    }

    [SkippableFact(DisplayName = "an unchanged unique index is kept in a session that quotes every identifier")]
    public Task A_unique_index_in_a_quoting_session_is_kept() => AssertKeptAsync("ix_quote_all_unique", true, true);

    [SkippableFact(DisplayName = "an unchanged index is kept in a session that quotes every identifier")]
    public Task A_session_that_quotes_every_identifier_keeps_its_index() =>
        AssertKeptAsync("ix_quote_all_kept", true);

    [SkippableFact(DisplayName = "a changed key replaces an index in a session that quotes every identifier")]
    public Task A_changed_key_replaces_the_index_in_a_quoting_session() =>
        AssertReplacedAsync("ix_quote_all_changed", true);
}
