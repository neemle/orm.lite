using System.Data.Common;
using Microsoft.Data.Sqlite;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

// ORML-442 on real SQLite files: SQLite folds the case of ASCII letters in a name and of nothing else, so a database
// may hold the tables "é" and "É". A rebuild (AlterColumn, AddColumn with an expression default, AddForeignKey,
// DropForeignKey, ConvertForeignKeyAction) changes the table the call names, takes only that table's indexes and
// triggers apart and puts them back, and the reader scan reads the views of the table it rebuilds, whichever twin is
// declared first.
public sealed class SqliteTwinTableRebuildTests
{
    private const string Lower = "é";

    private const string Upper = "É";

    private static OrmLiteOptions Options(SqliteFiles files) =>
        new() { Provider = "sqlite", Path = files.Path("twins.db") };

    private static (DbDataSource Source, ISqlProvider Provider) Open(SqliteFiles files) =>
        (SqliteProviderFactory.Instance.CreateDataSource(Options(files), DbLaneKind.Request),
            SqliteProviderFactory.Instance.CreateProvider(Options(files)));

    private static NodeList Cols(string column) => NodeList.Of(new Node[] { new ColumnRef(column) });

    private static AlterColumn ToText() =>
        new(Upper, "v", new TypeRef(ColumnType.Int32), new TypeRef(ColumnType.Text));

    private static string Table(string name, bool withKey) =>
        $"CREATE TABLE \"{name}\" (id INTEGER PRIMARY KEY, v INTEGER, w TEXT"
        + (withKey ? ", CONSTRAINT fk_v FOREIGN KEY (v) REFERENCES p(id)" : "") + ")";

    // Both twins, each with a row, an index and a trigger; the declared order is the caller's.
    private static async Task<SqliteConnection> CreateAsync(
        SqliteFiles files, bool upperFirst, bool withKey, params string[] more)
    {
        var connection = new SqliteConnection("Data Source=" + files.Path("twins.db") + ";Pooling=False");
        await connection.OpenAsync();
        await SqliteFiles.ExecAsync(connection, "CREATE TABLE p (id INTEGER PRIMARY KEY)");
        await SqliteFiles.ExecAsync(connection, "INSERT INTO p VALUES (1), (2)");
        foreach (var name in upperFirst ? new[] { Upper, Lower } : new[] { Lower, Upper })
        {
            await SqliteFiles.ExecAsync(connection, Table(name, withKey));
            var tag = name == Lower ? "lo" : "up";
            await SqliteFiles.ExecAsync(connection, $"CREATE INDEX ix_{tag} ON \"{name}\"(w)");
            await SqliteFiles.ExecAsync(
                connection, $"CREATE TRIGGER tr_{tag} AFTER INSERT ON \"{name}\" BEGIN SELECT 1; END");
        }
        var big = withKey ? 1 : 10;
        await SqliteFiles.ExecAsync(
            connection, $"INSERT INTO \"{Lower}\" VALUES (1, {big}, 'lower'), (2, 2, 'lower2')");
        await SqliteFiles.ExecAsync(
            connection, $"INSERT INTO \"{Upper}\" VALUES (1, {big}, 'upper'), (2, 2, 'upper2')");
        foreach (var statement in more) await SqliteFiles.ExecAsync(connection, statement);
        return connection;
    }

    private static async Task<string> ScalarTextAsync(DbConnection connection, string sql) =>
        (string)(await SqliteFiles.ScalarAsync(connection, sql))!;

    private static Task<string> StoredAsync(DbConnection connection, string name) =>
        ScalarTextAsync(connection, $"SELECT sql FROM sqlite_schema WHERE name = '{name}'");

    private static async Task<long> CountAsync(DbConnection connection, string sql) =>
        Convert.ToInt64(await SqliteFiles.ScalarAsync(connection, sql));

    private static Task<string> TableOfAsync(DbConnection connection, string objectName) =>
        ScalarTextAsync(connection, $"SELECT tbl_name FROM sqlite_schema WHERE name = '{objectName}'");

    // The objects a rebuild of one twin must leave alone and put back, in both twins.
    private static async Task AssertObjectsAsync(DbConnection connection)
    {
        foreach (var name in new[] { "ix_lo", "ix_up", "tr_lo", "tr_up" })
            Assert.Equal(1L, await CountAsync(connection, $"SELECT count(*) FROM sqlite_schema WHERE name = '{name}'"));
        Assert.Equal(Lower, await TableOfAsync(connection, "ix_lo"));
        Assert.Equal(Upper, await TableOfAsync(connection, "ix_up"));
        Assert.Equal(Lower, await TableOfAsync(connection, "tr_lo"));
        Assert.Equal(Upper, await TableOfAsync(connection, "tr_up"));
        Assert.Equal(2L, await CountAsync(connection, $"SELECT count(*) FROM \"{Lower}\""));
        Assert.Equal(2L, await CountAsync(connection, $"SELECT count(*) FROM \"{Upper}\""));
    }

    [Theory(DisplayName = "SQLite: a facet change naming the table É changes that table and leaves é as stored")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Facet_change_edits_the_named_table(bool upperFirst)
    {
        using var files = new SqliteFiles();
        var (source, provider) = Open(files);
        await using var connection = await CreateAsync(files, upperFirst, false);
        var lowerBefore = await StoredAsync(connection, Lower);

        await MigrationRunner.ApplyAsync(
            source, provider, [new AlterColumn(Upper, "v", Default: new IntLit(7), Nullable: false)]);

        Assert.Contains("NOT NULL DEFAULT 7", await StoredAsync(connection, Upper), StringComparison.Ordinal);
        Assert.Equal(lowerBefore, await StoredAsync(connection, Lower));
        await AssertObjectsAsync(connection);
    }

    [Theory(DisplayName = "SQLite: a type change of É under a view of é rebuilds É, the view answers as before")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Type_change_under_a_view_of_the_twin(bool upperFirst)
    {
        using var files = new SqliteFiles();
        var (source, provider) = Open(files);
        await using var connection = await CreateAsync(
            files, upperFirst, false, $"CREATE VIEW v_lo AS SELECT id FROM \"{Lower}\" WHERE v > 3");
        var lowerBefore = await StoredAsync(connection, Lower);
        Assert.Equal(1L, await CountAsync(connection, "SELECT count(*) FROM v_lo"));

        await MigrationRunner.ApplyAsync(source, provider, [ToText()]);

        Assert.Contains("text", await StoredAsync(connection, Upper), StringComparison.Ordinal);
        Assert.Equal(lowerBefore, await StoredAsync(connection, Lower));
        Assert.Equal(1L, await CountAsync(connection, "SELECT count(*) FROM v_lo"));
        Assert.Equal("integer", await ScalarTextAsync(connection, $"SELECT typeof(v) FROM \"{Lower}\" WHERE id = 1"));
        Assert.Equal("text", await ScalarTextAsync(connection, $"SELECT typeof(v) FROM \"{Upper}\" WHERE id = 1"));
        await AssertObjectsAsync(connection);
    }

    [Theory(DisplayName = "SQLite: a type change of É under a view that reads É is refused by name, nothing changes")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Type_change_under_a_view_of_the_named_table_is_refused(bool upperFirst)
    {
        using var files = new SqliteFiles();
        var (source, provider) = Open(files);
        await using var connection = await CreateAsync(
            files, upperFirst, false, $"CREATE VIEW v_up AS SELECT id FROM \"{Upper}\" WHERE v > 3");
        var before = (await StoredAsync(connection, Upper), await StoredAsync(connection, Lower));

        var refusal = await Assert.ThrowsAsync<NotSupportedException>(
            () => MigrationRunner.ApplyAsync(source, provider, [ToText()]));

        Assert.Contains("the view 'v_up'", refusal.Message, StringComparison.Ordinal);
        Assert.Equal(before, (await StoredAsync(connection, Upper), await StoredAsync(connection, Lower)));
        Assert.Equal(1L, await CountAsync(connection, "SELECT count(*) FROM v_up"));
    }

    [Theory(DisplayName = "SQLite: an AddColumn rebuild naming É changes that table and leaves é as stored")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Add_column_rebuild_edits_the_named_table(bool upperFirst)
    {
        using var files = new SqliteFiles();
        var (source, provider) = Open(files);
        await using var connection = await CreateAsync(files, upperFirst, false);
        var lowerBefore = await StoredAsync(connection, Lower);
        var created = new ColumnDef("created", new TypeRef(ColumnType.Timestamp), true, false, Defaults.Now);

        await MigrationRunner.ApplyAsync(source, provider, [new AddColumn(Upper, created)]);

        Assert.Contains("created", await StoredAsync(connection, Upper), StringComparison.Ordinal);
        Assert.Equal(lowerBefore, await StoredAsync(connection, Lower));
        await AssertObjectsAsync(connection);
    }

    [Theory(DisplayName = "SQLite: AddForeignKey naming the table É changes that table and leaves é as stored")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Add_foreign_key_edits_the_named_table(bool upperFirst)
    {
        using var files = new SqliteFiles();
        var (source, provider) = Open(files);
        await using var connection = await CreateAsync(
            files,
            upperFirst,
            false,
            $"UPDATE \"{Lower}\" SET v = 1 WHERE v = 10",
            $"UPDATE \"{Upper}\" SET v = 1 WHERE v = 10");
        var lowerBefore = await StoredAsync(connection, Lower);

        await MigrationRunner.ApplyAsync(
            source, provider, [new AddForeignKey("fk_v", Upper, Cols("v"), "p", Cols("id"), null, null)]);

        Assert.Contains("fk_v", await StoredAsync(connection, Upper), StringComparison.Ordinal);
        Assert.Equal(lowerBefore, await StoredAsync(connection, Lower));
        await AssertObjectsAsync(connection);
    }

    [Theory(DisplayName = "SQLite: DropForeignKey naming the table É changes that table and leaves the key of é")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Drop_foreign_key_edits_the_named_table(bool upperFirst)
    {
        using var files = new SqliteFiles();
        var (source, provider) = Open(files);
        await using var connection = await CreateAsync(files, upperFirst, true);
        var lowerBefore = await StoredAsync(connection, Lower);

        await MigrationRunner.ApplyAsync(source, provider, [new DropForeignKey("fk_v", Upper)]);

        Assert.DoesNotContain("fk_v", await StoredAsync(connection, Upper), StringComparison.Ordinal);
        Assert.Equal(lowerBefore, await StoredAsync(connection, Lower));
        Assert.Contains("fk_v", lowerBefore, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "SQLite: ConvertForeignKeyAction naming the table É changes that table, not é")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Convert_foreign_key_edits_the_named_table(bool upperFirst)
    {
        using var files = new SqliteFiles();
        var (source, provider) = Open(files);
        await using var connection = await CreateAsync(files, upperFirst, true);
        var lowerBefore = await StoredAsync(connection, Lower);
        var convert = new ConvertForeignKeyAction(
            Upper, "fk_v", Cols("v"), "p", Cols("id"),
            ReferentialAction.Cascade, ReferentialAction.NoAction, ReferentialAction.NoAction);

        await MigrationRunner.ApplyAsync(source, provider, [convert]);

        Assert.Contains("ON DELETE CASCADE", await StoredAsync(connection, Upper), StringComparison.OrdinalIgnoreCase);
        Assert.Equal(lowerBefore, await StoredAsync(connection, Lower));
    }
}
