// Provenance (ORML-409, section 803 FULL, round 1): written for the finding F11-B1 (the index of a partitioned table
// is written ON ONLY); placed with the fix of the same commit.
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Npgsql;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

// ORML-409 C2 (chunk B, second opinion): the block strips "CREATE [UNIQUE ]INDEX <name> ON <schema>.<table> USING ".
// pg_get_indexdef writes "ON ONLY <schema>.<table>" for the index of a partitioned table, which that prefix cannot
// match, so the stored side is compared whole and the index is replaced on every run.
public sealed class PostgresReconcilePartitionedKeepTests
{
    private static ReconcileIndexes Reconcile(string index, string table, string column = "k") => new([
        new ReconcileIndex(
            new CreateIndex(index, table, NodeList.Of([new ColumnRef(column)])),
            NodeList.Of([new ColumnRef(column)]))]);

    private static async Task RawAsync(NpgsqlDataSource source, string sql)
    {
        await using var connection = await source.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    private static async Task<string?> OidAsync(NpgsqlDataSource source, string index)
    {
        await using var connection = await source.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT c.oid::text FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace "
            + "WHERE c.relname = @name AND n.nspname = 'public'";
        command.Parameters.AddWithValue("name", index);
        return (await command.ExecuteScalarAsync())?.ToString();
    }

    [SkippableFact(DisplayName = "an unchanged index on a partitioned table is kept")]
    public async Task An_unchanged_index_on_a_partitioned_table_is_kept()
    {
        await using var server = PostgresServer.Require();
        await using var source = NpgsqlDataSource.Create(await server.CreateDatabaseAsync());
        await RawAsync(source,
            "CREATE TABLE parts (id bigint, k integer) PARTITION BY RANGE (k); "
            + "CREATE TABLE parts_low PARTITION OF parts FOR VALUES FROM (1) TO (1000);");
        await MigrationRunner.ApplyAsync(source, PostgresProvider.Instance, [Reconcile("ix_parts_kept", "parts")]);
        var first = await OidAsync(source, "ix_parts_kept");
        Assert.NotNull(first);

        await MigrationRunner.ApplyAsync(source, PostgresProvider.Instance, [Reconcile("ix_parts_kept", "parts")]);

        Assert.Equal(first, await OidAsync(source, "ix_parts_kept"));
    }

    [SkippableFact(DisplayName = "a changed column of an index on a partitioned table still replaces the index")]
    public async Task A_changed_column_on_a_partitioned_table_replaces_the_index()
    {
        await using var server = PostgresServer.Require();
        await using var source = NpgsqlDataSource.Create(await server.CreateDatabaseAsync());
        await RawAsync(source,
            "CREATE TABLE parts (id bigint, k integer) PARTITION BY RANGE (k); "
            + "CREATE TABLE parts_low PARTITION OF parts FOR VALUES FROM (1) TO (1000);");
        await MigrationRunner.ApplyAsync(source, PostgresProvider.Instance, [Reconcile("ix_parts_moved", "parts")]);
        var first = await OidAsync(source, "ix_parts_moved");
        Assert.NotNull(first);

        await MigrationRunner.ApplyAsync(source, PostgresProvider.Instance,
            [Reconcile("ix_parts_moved", "parts", "id")]);

        Assert.NotEqual(first, await OidAsync(source, "ix_parts_moved"));
    }

    [SkippableFact(DisplayName = "an index inherited by a partitioned partition is written ON and kept")]
    public async Task An_inherited_index_of_a_partitioned_partition_is_kept()
    {
        await using var server = PostgresServer.Require();
        await using var source = NpgsqlDataSource.Create(await server.CreateDatabaseAsync());
        await RawAsync(source,
            "CREATE TABLE parts (id bigint, k integer) PARTITION BY RANGE (k); "
            + "CREATE TABLE parts_mid PARTITION OF parts FOR VALUES FROM (1) TO (1000) PARTITION BY RANGE (k); "
            + "CREATE INDEX ix_parts_root ON parts (k);");
        var inherited = await InheritedNameAsync(source);
        await MigrationRunner.ApplyAsync(source, PostgresProvider.Instance, [Reconcile(inherited, "parts_mid")]);
        var first = await OidAsync(source, inherited);
        Assert.NotNull(first);

        await MigrationRunner.ApplyAsync(source, PostgresProvider.Instance, [Reconcile(inherited, "parts_mid")]);

        Assert.Equal(first, await OidAsync(source, inherited));
    }

    private static async Task<string> InheritedNameAsync(NpgsqlDataSource source)
    {
        await using var connection = await source.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT indexname FROM pg_indexes WHERE tablename = 'parts_mid'";
        return (string)(await command.ExecuteScalarAsync())!;
    }
}
