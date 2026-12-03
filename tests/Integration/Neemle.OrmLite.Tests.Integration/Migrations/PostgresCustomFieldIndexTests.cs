using Neemle.OrmLite.Postgres;
using Npgsql;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

// ORML-312 on a real PostgreSQL: the custom field indexes (text with COLLATE "C", number, flag, unique) are created by a run,
// listed through pg_get_indexdef, used by the ORML-311 marker read with sequential scans off in the test session only, and
// dropped by the derived Down; an instant field is refused by name before any statement of the unit; a reconcile of a term
// creates, keeps and replaces it.
public sealed class PostgresCustomFieldIndexTests
{
    [SkippableFact(DisplayName = "ORML-312 AC2 custom field indexes are created, listed, used by the marker read, unique where asked and dropped by the derived Down on PostgreSQL, and an instant is refused by name")]
    public async Task Custom_field_indexes_on_postgres()
    {
        await using var server = PostgresServer.Require();
        await using var source = NpgsqlDataSource.Create(await server.CreateDatabaseAsync());

        await new CustomFieldIndexScenario(source, PostgresProvider.Instance, sqlite: false).RunAsync();
    }

    [SkippableFact(DisplayName = "ORML-312 AC2 a reconcile of a custom field term creates it, keeps it, and replaces it when the field or the read kind changes on PostgreSQL")]
    public async Task Reconcile_custom_field_on_postgres()
    {
        await using var server = PostgresServer.Require();
        await using var source = NpgsqlDataSource.Create(await server.CreateDatabaseAsync());

        await new CustomFieldIndexScenario(source, PostgresProvider.Instance, sqlite: false).ReconcileAsync();
    }
}
