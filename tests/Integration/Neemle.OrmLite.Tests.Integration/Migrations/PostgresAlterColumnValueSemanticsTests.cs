using Neemle.OrmLite.Postgres;
using Npgsql;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

public sealed class PostgresAlterColumnValueSemanticsTests
{
    private const string TypeQuery = "SELECT format_type(a.atttypid, a.atttypmod) FROM pg_attribute a WHERE a.attrelid = '{0}'::regclass AND a.attname = '{1}'";

    private const string DefaultQuery = "SELECT column_default FROM information_schema.columns WHERE table_name = '{0}' AND column_name = '{1}'";

    private static readonly ValueSemanticsExpectation Expected = new(
        "refused: column 'v' of table 'l2' is bigint, not the integer the migration states; nothing was changed.; type=bigint; value=9007199254740993",
        "true",
        "true",
        "refused SQLSTATE 22P02; default=none; row=NULL; seeded=5; recorded=0");

    private static async Task Run(Func<AlterColumnValueSemanticsScenario, Task> body)
    {
        var server = PostgresServer.Require();
        var database = await server.CreateDatabaseAsync();
        var source = NpgsqlDataSource.Create(database);
        await using (server)
        await using (source)
            await body(new AlterColumnValueSemanticsScenario(source, PostgresProvider.Instance, TypeQuery, DefaultQuery, Expected));
    }

    [SkippableFact(DisplayName = "PostgreSQL L2: a stale Int32 From over an Int64 column holding 9007199254740993 is refused by naming the column, the table and both types, and the column and the value stay")]
    public Task L2_stale_int32_from_is_refused() => Run(s => s.L2_stale_int32_from_on_an_int64_column_Async());

    [SkippableFact(DisplayName = "PostgreSQL L4a: SetDefault(true) on a text column is accepted, the catalogue keeps true and a row without the column reads true")]
    public Task L4a_bool_default_on_text_column() => Run(s => s.L4a_bool_default_on_a_text_column_Async());

    [SkippableFact(DisplayName = "PostgreSQL L4b: a text default on an integer column is refused by the engine (SQLSTATE 22P02), and the column keeps no default and the unit is not recorded")]
    public Task L4b_text_default_on_integer_column() => Run(s => s.L4b_text_default_on_an_integer_column_Async());
}
