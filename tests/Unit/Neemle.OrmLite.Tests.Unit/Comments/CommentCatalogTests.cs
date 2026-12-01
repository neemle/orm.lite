using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Neemle.OrmLite.Tests.Unit.Doubles;

namespace Neemle.OrmLite.Tests.Unit.Comments;

// ORML-283: the read-back. PostgreSQL asks the catalog (the query is built from nodes), SQLite has no comment store and
// answers null without opening anything, and a catalog that implements only the five older members refuses by name
// instead of answering "no comment" for a database full of them.
public sealed class CommentCatalogTests
{
    private static PostgresCatalog Catalog(FakeDatabase database) => new(PostgresProvider.Instance, new FakeConnection(database));

    private static FakeDatabase Answering(object? comment) =>
        new FakeDatabase().Answer(FakeDatabase.Rows([("comment", comment)]));

    [Fact(DisplayName = "PostgreSQL reads a table comment from the catalog of tables only, and returns the stored text")]
    public async Task A_table_comment_is_read()
    {
        var database = Answering("the documents");

        var text = await Catalog(database).TableCommentAsync("docs");

        Assert.Equal("the documents", text);
        var sql = Assert.Single(database.Executed).Text;
        Assert.Contains("obj_description(c.oid, 'pg_class')", sql, StringComparison.Ordinal);
        Assert.Contains("c.oid = to_regclass('\"docs\"')", sql, StringComparison.Ordinal);
        Assert.Contains("c.relkind IN ('r', 'p')", sql, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "PostgreSQL reads a column comment by column name among the live columns of the table, and returns the stored text")]
    public async Task A_column_comment_is_read()
    {
        var database = Answering("the title");

        var text = await Catalog(database).ColumnCommentAsync("docs", "title");

        Assert.Equal("the title", text);
        var sql = Assert.Single(database.Executed).Text;
        Assert.Contains("col_description(a.attrelid, a.attnum)", sql, StringComparison.Ordinal);
        Assert.Contains("a.attrelid = to_regclass('\"docs\"')", sql, StringComparison.Ordinal);
        Assert.Contains("a.attname = 'title'", sql, StringComparison.Ordinal);
        Assert.Contains("a.attnum > 0", sql, StringComparison.Ordinal);
        Assert.Contains("NOT a.attisdropped", sql, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a null comment, and an object that is not there, both read as null")]
    public async Task No_comment_is_null()
    {
        Assert.Null(await Catalog(Answering(null)).TableCommentAsync("docs"));
        Assert.Null(await Catalog(Answering(null)).ColumnCommentAsync("docs", "title"));
        Assert.Null(await Catalog(new FakeDatabase()).TableCommentAsync("missing"));
        Assert.Null(await Catalog(new FakeDatabase()).ColumnCommentAsync("docs", "missing"));
    }

    [Fact(DisplayName = "a table name and a column name that hold a quote are written as quoted names and string values, never as text")]
    public async Task Names_are_quoted()
    {
        var database = new FakeDatabase();

        await Catalog(database).ColumnCommentAsync("we\"ird", "it's");

        var sql = Assert.Single(database.Executed).Text;
        Assert.Contains("to_regclass('\"we\"\"ird\"')", sql, StringComparison.Ordinal);
        Assert.Contains("a.attname = 'it''s'", sql, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the cancellation token reaches the command: a cancelled token ends the read")]
    public async Task The_token_reaches_the_command()
    {
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Catalog(new FakeDatabase()).TableCommentAsync("docs", cancelled.Token));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Catalog(new FakeDatabase()).ColumnCommentAsync("docs", "title", cancelled.Token));
    }

    [Fact(DisplayName = "a missing or empty table or column name is refused by name before the catalog is asked")]
    public async Task Names_are_required()
    {
        var database = new FakeDatabase();
        var catalog = Catalog(database);

        Assert.Equal("table", (await Assert.ThrowsAsync<ArgumentNullException>(() => catalog.TableCommentAsync(null!))).ParamName);
        Assert.Equal("table", (await Assert.ThrowsAsync<ArgumentException>(() => catalog.TableCommentAsync(""))).ParamName);
        Assert.Equal("table", (await Assert.ThrowsAsync<ArgumentNullException>(() => catalog.ColumnCommentAsync(null!, "c"))).ParamName);
        Assert.Equal("table", (await Assert.ThrowsAsync<ArgumentException>(() => catalog.ColumnCommentAsync("", "c"))).ParamName);
        Assert.Equal("column", (await Assert.ThrowsAsync<ArgumentNullException>(() => catalog.ColumnCommentAsync("t", null!))).ParamName);
        Assert.Equal("column", (await Assert.ThrowsAsync<ArgumentException>(() => catalog.ColumnCommentAsync("t", ""))).ParamName);
        Assert.Empty(database.Executed);
    }

    [Fact(DisplayName = "the SQLite catalog answers null for a table and a column without touching its connection: SQLite has no comment store")]
    public async Task Sqlite_has_no_comments()
    {
        var database = new FakeDatabase();
        var catalog = SqliteProvider.Instance.CreateCatalog(new FakeConnection(database));

        Assert.Null(await catalog.TableCommentAsync("docs"));
        Assert.Null(await catalog.ColumnCommentAsync("docs", "title"));
        Assert.Empty(database.Executed);
    }

    // A catalog that implements the five members the port had before comments, as a decorator written earlier would.
    private sealed class FiveMembers : ISchemaCatalog
    {
        public Task<bool> TableExistsAsync(string table, CancellationToken ct = default) => Task.FromResult(true);

        public Task<CatalogView?> ViewAsync(string view, CancellationToken ct = default) => Task.FromResult<CatalogView?>(null);

        public Task<IReadOnlyList<CatalogColumn>> ColumnsAsync(string table, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<CatalogColumn>>([]);

        public Task<IReadOnlyList<CatalogIndex>> IndexesAsync(string table, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<CatalogIndex>>([]);

        public Task<IReadOnlyList<CatalogForeignKey>> ForeignKeysAsync(string table, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<CatalogForeignKey>>([]);
    }

    [Fact(DisplayName = "a catalog that does not implement the comment reads refuses by name with a faulted task, never null, and the message names the type, both members and the capability")]
    public async Task The_default_refuses()
    {
        ISchemaCatalog catalog = new FiveMembers();

        var table = catalog.TableCommentAsync("docs");
        var column = catalog.ColumnCommentAsync("docs", "title");

        Assert.True(table.IsFaulted);
        Assert.True(column.IsFaulted);
        foreach (var refusal in new[]
                 {
                     await Assert.ThrowsAsync<NotSupportedException>(() => table),
                     await Assert.ThrowsAsync<NotSupportedException>(() => column),
                 })
        {
            Assert.Contains("FiveMembers", refusal.Message, StringComparison.Ordinal);
            Assert.Contains("TableCommentAsync", refusal.Message, StringComparison.Ordinal);
            Assert.Contains("ColumnCommentAsync", refusal.Message, StringComparison.Ordinal);
            Assert.Contains("ObjectComment", refusal.Message, StringComparison.Ordinal);
        }
    }
}
