// Provenance (ORML-289, FULL, round 1): reviewer-authored, placed unchanged except this header, the Skip constant with its use.
// HELD (section 803.8) and allow-listed in tests/integration-allowlist.txt: a PostgreSQL reconcile of an unchanged index whose key holds an ON <table> USING text drops and recreates it (ExactDefinition replaces every occurrence); ORML-409 owes the fix or the decision.
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Npgsql;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

// Round one, new attack on real PostgreSQL (Speed). PostgresLowering.ExactDefinition strips the table part from the live
// definition with replace(), which rewrites EVERY occurrence of " ON public.docs USING " (including one inside a key
// literal), while the probe side strips only the first occurrence (regexp_replace without 'g'). A JSON key that holds that
// text never compares equal, so each reconcile of an unchanged index drops and recreates it under an ACCESS EXCLUSIVE lock.
public sealed class RoundOnePostgresReconcileChurnTests
{
    private const string Held = "HELD (section 803.8): ORML-409 owes the fix or the decision (ORML-289 FULL round 1).";

    private const string Index = "ix_round_one_churn";

    private const string Key = "x ON public.docs USING y";

    private static ReconcileIndexes Reconcile() => new([new ReconcileIndex(
        new CreateIndex(Index, "docs", NodeList.Of([IndexTerm.JsonKeyOf("doc", Key).ToNode()])),
        NodeList.Of([new ColumnRef("doc")]))]);

    [SkippableFact(DisplayName = "reconciling an unchanged JSON-key index whose key holds a table pattern keeps the same index on PostgreSQL", Skip = Held)]
    public async Task Reconcile_keeps_an_unchanged_index_whose_key_holds_a_table_pattern()
    {
        await using var server = PostgresServer.Require();
        await using var source = NpgsqlDataSource.Create(await server.CreateDatabaseAsync());
        await MigrationRunner.ApplyAsync(source, PostgresProvider.Instance,
            [new CreateTable("docs", [new ColumnDef("doc", new TypeRef(ColumnType.Json))])]);
        await MigrationRunner.ApplyAsync(source, PostgresProvider.Instance, [Reconcile()]);
        var first = await OidAsync(source);
        Assert.NotNull(first);

        await MigrationRunner.ApplyAsync(source, PostgresProvider.Instance, [Reconcile()]);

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
