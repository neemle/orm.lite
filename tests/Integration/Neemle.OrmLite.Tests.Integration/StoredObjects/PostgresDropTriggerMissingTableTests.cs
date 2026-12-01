// §803 reviewer test of ORML-288 (FULL, round 2), admitted as written; the only edit is this header.
// Provenance: item ORML-288, pass FULL, round 2.
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Npgsql;

namespace Neemle.OrmLite.Tests.Integration.StoredObjects;

public sealed class PostgresDropTriggerMissingTableTests
{
    [SkippableFact(DisplayName = "DROP TRIGGER on a missing table is a no-op with ifExists and fails with undefined_table without it, on PostgreSQL")]
    public async Task Missing_table_with_and_without_if_exists()
    {
        await using var server = PostgresServer.Require();
        var database = await server.CreateDatabaseAsync();
        await using var source = NpgsqlDataSource.Create(database);

        await MigrationRunner.ApplyAsync(source, PostgresProvider.Instance,
            [new DropTrigger("no_such_table", "tr_missing")]);
        var error = await Assert.ThrowsAsync<PostgresException>(() =>
            MigrationRunner.ApplyAsync(source, PostgresProvider.Instance,
                [new DropTrigger("no_such_table", "tr_missing", false)]));
        Assert.Equal("42P01", error.SqlState);
    }
}
