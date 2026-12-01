using Npgsql;
using Neemle.OrmLite.Postgres;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

// ORML-278 on a real PostgreSQL: the actions and the columns the builder writes are the ones the server's catalog
// reads back, and the server enforces them.
public sealed class PostgresForeignKeyActionTests
{
    [SkippableFact(DisplayName = "foreign keys written with the builder carry their actions and columns on PostgreSQL, the server enforces cascade, set null and the two-column key, and the revert drops them")]
    public async Task Foreign_key_actions_on_postgres()
    {
        await using var server = PostgresServer.Require();
        var database = await server.CreateDatabaseAsync();
        await using var source = NpgsqlDataSource.Create(database);

        await new ForeignKeyActionScenario(
            source,
            PostgresProvider.Instance,
            () => new NpgsqlConnection(database),
            null,
            e => e is PostgresException { SqlState: "23503" }).RunAsync();
    }
}
