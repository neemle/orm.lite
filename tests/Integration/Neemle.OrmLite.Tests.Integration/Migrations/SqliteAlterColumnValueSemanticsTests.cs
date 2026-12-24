using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

public sealed class SqliteAlterColumnValueSemanticsTests
{
    private static readonly ValueSemanticsExpectation Expected = new(
        "applied; type=real; value=9007199254740992; clr=Double",
        "true",
        "1",
        "accepted; default='abc'; row=abc; seeded=5; recorded=1");

    private static AlterColumnValueSemanticsScenario Scenario(SqliteFiles files)
    {
        var options = new OrmLiteOptions { Provider = "sqlite", Path = files.Path("value-semantics.db") };
        return new AlterColumnValueSemanticsScenario(
            SqliteProviderFactory.Instance.CreateDataSource(options, DbLaneKind.Request),
            SqliteProviderFactory.Instance.CreateProvider(options),
            "SELECT type FROM pragma_table_info('{0}') WHERE name = '{1}'",
            "SELECT dflt_value FROM pragma_table_info('{0}') WHERE name = '{1}'",
            Expected);
    }

    [Fact(DisplayName = "SQLite L2: a stale Int32 From over an Int64 column holding 9007199254740993 is not refused, the column becomes real and the value reads back 9007199254740992")]
    public async Task L2_stale_int32_from_rounds()
    {
        using var files = new SqliteFiles();
        await Scenario(files).L2_stale_int32_from_on_an_int64_column_Async();
    }

    [Fact(DisplayName = "SQLite L4a: SetDefault(true) on a text column is accepted, the catalogue keeps true and a row without the column reads 1")]
    public async Task L4a_bool_default_on_text_column()
    {
        using var files = new SqliteFiles();
        await Scenario(files).L4a_bool_default_on_a_text_column_Async();
    }

    [Fact(DisplayName = "SQLite L4b: a text default on an integer column is accepted, the catalogue keeps the quoted text and a row without the column reads it")]
    public async Task L4b_text_default_on_integer_column()
    {
        using var files = new SqliteFiles();
        await Scenario(files).L4b_text_default_on_an_integer_column_Async();
    }

    [Fact(DisplayName = "SQLite L9: a change that plans nothing, with no violation in the database, passes and leaves the tables byte-identical")]
    public async Task L9_noop_change_control()
    {
        using var files = new SqliteFiles();
        await Scenario(files).L9_noop_change_passes_and_leaves_the_tables_identical_Async();
    }

    [Fact(DisplayName = "SQLite L9: a change that plans nothing still fails the unit on a foreign key violation of an unrelated table and changes nothing")]
    public async Task L9_noop_change_over_unrelated_violation()
    {
        using var files = new SqliteFiles();
        await Scenario(files).L9_noop_change_over_an_unrelated_violation_fails_the_unit_Async();
    }
}
