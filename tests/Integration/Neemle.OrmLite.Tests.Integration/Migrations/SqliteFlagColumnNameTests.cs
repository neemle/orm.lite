using System.Data.Common;
using Microsoft.Data.Sqlite;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

// ORML-353 (D2) on real SQLite, on a table that has columns called true and false: a flag the library writes in an
// expression is the number 1 or 0, so it never reads one of those columns (a CHECK and a data operation's WHERE),
// and a flag in a column DEFAULT, which cannot see a column, keeps the words and gives 1 and 0.
public sealed class SqliteFlagColumnNameTests
{
    private static (DbDataSource Source, ISqlProvider Provider) Open(SqliteFiles files)
    {
        var options = new OrmLiteOptions { Provider = "sqlite", Path = files.Path("flag_columns.db") };
        return (SqliteProviderFactory.Instance.CreateDataSource(options, DbLaneKind.Request),
            SqliteProviderFactory.Instance.CreateProvider(options));
    }

    private static Node Table() => new CreateTable("flags", NodeList.Of(
    [
        new ColumnDef("id", new TypeRef(ColumnType.Int64), false, true),
        new ColumnDef("true", new TypeRef(ColumnType.Int32), false),
        new ColumnDef("false", new TypeRef(ColumnType.Int32), false),
        new ColumnDef("seen", new TypeRef(ColumnType.Bool), false, false, new BoolLit(true)),
        new ColumnDef("hidden", new TypeRef(ColumnType.Bool), false, false, new BoolLit(false)),
        new ColumnDef("active", new TypeRef(ColumnType.Bool), false)
        {
            Check = new CheckDef(
                "ck_active", new Compare(CompareOp.NotEqual, new ColumnRef("active"), new BoolLit(false))),
        },
    ]));

    private static async Task<string?> ScalarAsync(DbDataSource source, string sql)
    {
        await using var connection = await source.OpenConnectionAsync();
        return (await SqliteFiles.ScalarAsync(connection, sql))?.ToString();
    }

    private static async Task ExecAsync(DbDataSource source, string sql)
    {
        await using var connection = await source.OpenConnectionAsync();
        await SqliteFiles.ExecAsync(connection, sql);
    }

    [Fact(DisplayName = "a CHECK that compares a column with a flag does not read the columns called true and false")]
    public async Task A_check_does_not_read_a_column_called_true()
    {
        using var files = new SqliteFiles();
        var (source, provider) = Open(files);
        await MigrationRunner.ApplyAsync(source, provider, [Table()]);

        await ExecAsync(source, "INSERT INTO flags (id, \"true\", \"false\", active) VALUES (1, 0, 1, 1)");
        var refused = await Assert.ThrowsAsync<SqliteException>(
            () => ExecAsync(source, "INSERT INTO flags (id, \"true\", \"false\", active) VALUES (2, 1, 0, 0)"));

        Assert.Equal(19, refused.SqliteErrorCode);
        var definition = await ScalarAsync(source, "SELECT sql FROM sqlite_master WHERE name = 'flags'");
        Assert.Contains("CHECK (\"active\" <> 0)", definition);
    }

    [Fact(DisplayName = "a DEFAULT true or false gives 1 or 0 although such columns exist, and keeps the words")]
    public async Task A_default_keeps_the_words_and_gives_a_number()
    {
        using var files = new SqliteFiles();
        var (source, provider) = Open(files);
        await MigrationRunner.ApplyAsync(source, provider, [Table()]);

        await ExecAsync(source, "INSERT INTO flags (id, \"true\", \"false\", active) VALUES (1, 0, 1, 1)");

        Assert.Equal("1", await ScalarAsync(source, "SELECT seen FROM flags"));
        Assert.Equal("0", await ScalarAsync(source, "SELECT hidden FROM flags"));
        var definition = await ScalarAsync(source, "SELECT sql FROM sqlite_master WHERE name = 'flags'");
        Assert.Contains("DEFAULT true", definition);
        Assert.Contains("DEFAULT false", definition);
    }

    [Fact(DisplayName = "a data operation that filters on a flag matches the rows where the flag column holds it")]
    public async Task A_data_operation_filters_on_the_flag()
    {
        using var files = new SqliteFiles();
        var (source, provider) = Open(files);
        await MigrationRunner.ApplyAsync(source, provider, [Table()]);
        await ExecAsync(source, "INSERT INTO flags (id, \"true\", \"false\", active, seen) VALUES (1, 0, 1, 1, 1)");
        await ExecAsync(source, "INSERT INTO flags (id, \"true\", \"false\", active, seen) VALUES (2, 1, 0, 1, 0)");

        var builder = new MigrationBuilder(provider).DeleteDataWhere(
            "flags", ColumnPredicate.Equal(ColumnValue.Column("seen"), ColumnValue.Bool(true)));
        await MigrationRunner.ApplyAsync(source, provider, builder.Nodes);

        Assert.Equal("2", await ScalarAsync(source, "SELECT id FROM flags"));
        Assert.Equal("1", await ScalarAsync(source, "SELECT count(*) FROM flags"));
    }
}
