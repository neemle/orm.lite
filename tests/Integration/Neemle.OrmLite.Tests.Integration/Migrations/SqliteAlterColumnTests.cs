using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

// ORML-282 on real SQLite: a column change is one rebuild of the table, rows, indexes, triggers, views and foreign keys kept.
public sealed class SqliteAlterColumnTests
{
    private static AlterColumnScenario Scenario(SqliteFiles files)
    {
        var path = files.Path("alter.db");
        var options = new OrmLiteOptions { Provider = "sqlite", Path = path };
        return new AlterColumnScenario(
            SqliteProviderFactory.Instance.CreateDataSource(options, DbLaneKind.Request),
            SqliteProviderFactory.Instance.CreateProvider(options),
            "SELECT type FROM pragma_table_info('{0}') WHERE name = '{1}'",
            "SELECT count(*) FROM sqlite_master WHERE type = 'index' AND name = '{0}'",
            "SELECT count(*) FROM pragma_foreign_key_check");
    }

    [Fact(DisplayName = "SQLite: type, default and nullability change on a populated table, each pair keeps its values, the index survives")]
    public async Task Per_facet()
    {
        using var files = new SqliteFiles();
        await Scenario(files).PerFacetAsync();
    }

    [Fact(DisplayName = "SQLite: a rebuild keeps rows, indexes, a trigger, a view and the foreign keys on both sides, and the later insert honours the new rule")]
    public async Task Preservation()
    {
        using var files = new SqliteFiles();
        await Scenario(files).PreservationAsync();
    }

    [Fact(DisplayName = "SQLite: a not-null rule over NULLs fails the unit and changes nothing")]
    public async Task Not_null_over_nulls()
    {
        using var files = new SqliteFiles();
        await Scenario(files).NotNullOverNullsAsync();
    }

    [Fact(DisplayName = "SQLite: a stale stated type fails the unit by naming the column")]
    public async Task Stale_from()
    {
        using var files = new SqliteFiles();
        await Scenario(files).StaleFromAsync();
    }

    [Fact(DisplayName = "SQLite: an AddColumn and an AlterColumn of it in one unit")]
    public async Task Add_then_alter()
    {
        using var files = new SqliteFiles();
        await Scenario(files).AddThenAlterInOneUnitAsync();
    }

    [Fact(DisplayName = "SQLite: a missing column and a missing table fail by name")]
    public async Task Missing_by_name()
    {
        using var files = new SqliteFiles();
        await Scenario(files).MissingByNameAsync();
    }

    [Fact(DisplayName = "SQLite: a hand-built change with no standard cast is refused before any unit of the run")]
    public async Task Invalid_node()
    {
        using var files = new SqliteFiles();
        await Scenario(files).InvalidNodeIsRefusedBeforeAnyUnitAsync();
    }

    [Fact(DisplayName = "SQLite: a decimal precision that fits passes and one that a value overflows fails and changes nothing")]
    public async Task Decimal_precision()
    {
        using var files = new SqliteFiles();
        await Scenario(files).DecimalPrecisionAsync();
    }

    [Fact(DisplayName = "SQLite: a view over the column survives the rebuild, and the drop-and-create workaround passes too")]
    public async Task Views()
    {
        using var files = new SqliteFiles();
        await Scenario(files).ViewsAsync();
    }

    [Fact(DisplayName = "SQLite: a type change under a partial index, a generated column or a view that reads the column is refused and changes nothing, a plain index is rebuilt")]
    public async Task Readers()
    {
        using var files = new SqliteFiles();
        await Scenario(files).ReadersAsync();
    }

    [Fact(DisplayName = "SQLite: a type change under a view that joins the table with NATURAL is refused and changes nothing, the view still reads its row")]
    public async Task Natural_readers()
    {
        using var files = new SqliteFiles();
        await Scenario(files).NaturalReadersAsync();
    }

    [Fact(DisplayName = "SQLite: a type change under a view that reads the column with single quotes (t.'a') is refused and changes nothing, the view still reads its row")]
    public async Task Quoted_name_readers()
    {
        using var files = new SqliteFiles();
        await Scenario(files).QuotedNameReadersAsync();
    }

    [Fact(DisplayName = "SQLite: two columns that differ only by the case of a non-ASCII letter are two columns, the one that is named is the one changed or dropped")]
    public async Task Non_ascii_case()
    {
        using var files = new SqliteFiles();
        await Scenario(files).NonAsciiCaseAsync();
    }

    [Fact(DisplayName = "SQLite: a declared Down reverts the change, and a migration without one is refused")]
    public async Task Down()
    {
        using var files = new SqliteFiles();
        await Scenario(files).DownAsync();
    }
}
