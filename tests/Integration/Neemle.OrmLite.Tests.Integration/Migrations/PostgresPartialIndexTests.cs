using Npgsql;
using Neemle.OrmLite.Postgres;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

// ORML-279 on a real PostgreSQL: the filter the builder writes is the index's WHERE, and the server enforces it.
public sealed class PostgresPartialIndexTests
{
    [SkippableFact(DisplayName = "partial indexes written with the builder are created with their filter, a unique one refuses a duplicate inside it and accepts one outside it, and the revert drops them")]
    public async Task Partial_indexes_on_postgres()
    {
        await using var server = PostgresServer.Require();
        var database = await server.CreateDatabaseAsync();
        await using var source = NpgsqlDataSource.Create(database);

        await new PartialIndexScenario(
            source,
            PostgresProvider.Instance,
            () => new NpgsqlConnection(database),
            e => e is PostgresException { SqlState: "23505" },
            "SELECT indexdef FROM pg_indexes WHERE indexname = '{0}'").RunAsync();
    }
}
