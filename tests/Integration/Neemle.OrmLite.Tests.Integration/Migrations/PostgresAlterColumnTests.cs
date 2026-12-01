using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Npgsql;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

// ORML-282 on a real PostgreSQL: a column change is one native statement. The facts the statement relies on (the clauses
// of one statement over an existing default, the default converted with the type, the catalogue's spelling of a type,
// the rounding of a scale reduction) are pinned here as evidence, not decided here.
public sealed class PostgresAlterColumnTests
{
    private const string TypeQuery = "SELECT format_type(a.atttypid, a.atttypmod) FROM pg_attribute a WHERE a.attrelid = '{0}'::regclass AND a.attname = '{1}'";

    private const string IndexQuery = "SELECT count(*) FROM pg_indexes WHERE indexname = '{0}'";

    private static async Task<(PostgresServer Server, AlterColumnScenario Scenario, string Database, NpgsqlDataSource Source)> OpenAsync()
    {
        var server = PostgresServer.Require();
        var database = await server.CreateDatabaseAsync();
        var source = NpgsqlDataSource.Create(database);
        var scenario = new AlterColumnScenario(source, PostgresProvider.Instance, TypeQuery, IndexQuery, null);
        return (server, scenario, database, source);
    }

    private static async Task Run(Func<AlterColumnScenario, Task> body)
    {
        var (server, scenario, _, source) = await OpenAsync();
        await using (server)
        await using (source) await body(scenario);
    }

    [SkippableFact(DisplayName = "PostgreSQL: type, default and nullability change on a populated table, each pair keeps its values, the index survives")]
    public Task Per_facet() => Run(s => s.PerFacetAsync());

    [SkippableFact(DisplayName = "PostgreSQL: a change keeps rows, indexes, a trigger and the foreign keys on both sides, and the later insert honours the new rule")]
    public Task Preservation() => Run(s => s.PreservationAsync());

    [SkippableFact(DisplayName = "PostgreSQL: a not-null rule over NULLs fails the unit and changes nothing")]
    public Task Not_null_over_nulls() => Run(s => s.NotNullOverNullsAsync());

    [SkippableFact(DisplayName = "PostgreSQL: a stale stated type fails the unit by naming the column")]
    public Task Stale_from() => Run(s => s.StaleFromAsync());

    [SkippableFact(DisplayName = "PostgreSQL: an AddColumn and an AlterColumn of it in one unit")]
    public Task Add_then_alter() => Run(s => s.AddThenAlterInOneUnitAsync());

    [SkippableFact(DisplayName = "PostgreSQL: a missing column and a missing table fail by name")]
    public Task Missing_by_name() => Run(s => s.MissingByNameAsync());

    [SkippableFact(DisplayName = "PostgreSQL: a hand-built change with no standard cast is refused before any unit of the run")]
    public Task Invalid_node() => Run(s => s.InvalidNodeIsRefusedBeforeAnyUnitAsync());

    [SkippableFact(DisplayName = "PostgreSQL: a decimal precision that fits passes and one that a value overflows fails and changes nothing")]
    public Task Decimal_precision() => Run(s => s.DecimalPrecisionAsync());

    [SkippableFact(DisplayName = "PostgreSQL: the engine refuses a type change under a view, and dropping and recreating the view is the way")]
    public Task Views() => Run(s => s.ViewsAsync());

    [SkippableFact(DisplayName = "PostgreSQL: a declared Down reverts the change, and a migration without one is refused")]
    public Task Down() => Run(s => s.DownAsync());

    [SkippableFact(DisplayName = "PostgreSQL facts: one statement over an existing default, the default converted with the type, the catalogue spellings, a scale reduction rounds")]
    public async Task Engine_facts()
    {
        var (server, _, database, source) = await OpenAsync();
        await using (server)
        await using (source)
        {
            await PostgresServer.ExecAsync(database,
                "CREATE TABLE facts (id integer PRIMARY KEY, a integer DEFAULT 5, b integer DEFAULT 5, u uuid DEFAULT '11111111-2222-3333-4444-555555555555', n numeric(12,4));"
                + "INSERT INTO facts (id, n) VALUES (1, 1.2355);"
                + "CREATE TABLE spell (a integer, b bigint, c numeric(10,2), d text, e uuid, f numeric, g double precision)");

            await MigrationRunner.ApplyAsync(source, PostgresProvider.Instance,
            [
                new AlterColumn("facts", "a", new TypeRef(ColumnType.Int32), new TypeRef(ColumnType.Int64), new IntLit(0), false, false),
                new AlterColumn("facts", "b", new TypeRef(ColumnType.Int32), new TypeRef(ColumnType.Text)),
                new AlterColumn("facts", "u", new TypeRef(ColumnType.Uuid), new TypeRef(ColumnType.Text)),
            ]);

            await using var connection = new NpgsqlConnection(database);
            await connection.OpenAsync();
            await Exec(connection, "INSERT INTO facts (id) VALUES (2)");
            Assert.Equal(0L, await Scalar(connection, "SELECT a FROM facts WHERE id = 2"));
            Assert.Equal("5", await Scalar(connection, "SELECT b FROM facts WHERE id = 2"));
            Assert.Equal("11111111-2222-3333-4444-555555555555", await Scalar(connection, "SELECT u FROM facts WHERE id = 2"));

            Assert.Equal(
                ["integer", "bigint", "numeric(10,2)", "text", "uuid", "numeric", "double precision"],
                await Column(connection, "SELECT format_type(atttypid, atttypmod) FROM pg_attribute WHERE attrelid = 'spell'::regclass AND attnum > 0 ORDER BY attnum"));

            // The premise of refusing a scale reduction: PostgreSQL rounds silently where SQLite's check would fail.
            await Exec(connection, "ALTER TABLE facts ALTER COLUMN n TYPE numeric(12,2)");
            Assert.Equal(1.24m, await Scalar(connection, "SELECT n FROM facts WHERE id = 1"));
        }
    }

    private static async Task Exec(NpgsqlConnection connection, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    private static async Task<object?> Scalar(NpgsqlConnection connection, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        return await command.ExecuteScalarAsync();
    }

    private static async Task<List<string>> Column(NpgsqlConnection connection, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync();
        var values = new List<string>();
        while (await reader.ReadAsync()) values.Add(reader.GetString(0));
        return values;
    }
}
