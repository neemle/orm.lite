using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Tests.Unit.Doubles;

namespace Neemle.OrmLite.Tests.Unit.Comments;

// ORML-400: the catalog comment reads hold the table and column names they address to the 63-byte identifier limit of
// PostgreSQL (NameRules.Name, the one length rule of ORML-376), before any command: to_regclass would cut a longer name
// at 63 bytes and answer for the table those bytes name. The limit counts UTF-8 bytes, so a short string of multibyte
// letters is over it. The held classes of the ORML-283 review pin one case each.
public sealed class CommentReadLengthTests
{
    // 63 bytes: 62 one-byte letters then one more. 64 bytes: the same and one more.
    private static readonly string At = new('t', 63);
    private static readonly string Over = new('t', 64);

    // 31 two-byte letters and a one-byte letter are 63 bytes in 32 chars; 32 two-byte letters are 64 bytes in 32 chars.
    private static readonly string MultibyteAt = new string('é', 31) + "t";
    private static readonly string MultibyteOver = new('é', 32);

    // A catalog over a database that answers each of the next reads with one row holding "a text".
    private static (PostgresCatalog Catalog, FakeDatabase Database) Catalog(int reads = 0)
    {
        var database = new FakeDatabase();
        for (var i = 0; i < reads; i++) database.Answer(FakeDatabase.Rows([("comment", "a text")]));
        return (new PostgresCatalog(PostgresProvider.Instance, new FakeConnection(database)), database);
    }

    [Fact(DisplayName = "a table name of 64 bytes is refused by the table read as a table name, before any command")]
    public async Task The_table_read_refuses_an_overoverlongtable()
    {
        var (catalog, database) = Catalog();

        var refusal = await Assert.ThrowsAsync<IdentifierTooLongException>(() => catalog.TableCommentAsync(Over));

        Assert.Equal("table", refusal.Kind);
        Assert.Equal(Over, refusal.Name);
        Assert.Equal(64, refusal.Bytes);
        Assert.Equal(63, refusal.Limit);
        Assert.Equal("postgres", refusal.Provider);
        Assert.Empty(database.Executed);
    }

    [Fact(DisplayName = "the column read refuses a 64-byte table as a table and a 64-byte column as a column")]
    public async Task The_column_read_refuses_either_name()
    {
        var (catalog, database) = Catalog();

        var table = await Assert.ThrowsAsync<IdentifierTooLongException>(() => catalog.ColumnCommentAsync(Over, "c"));
        var column = await Assert.ThrowsAsync<IdentifierTooLongException>(
            () => catalog.ColumnCommentAsync("docs", Over));

        Assert.Equal("table", table.Kind);
        Assert.Equal(Over, table.Name);
        Assert.Equal("column", column.Kind);
        Assert.Equal(Over, column.Name);
        Assert.Empty(database.Executed);
    }

    [Fact(DisplayName = "a name of exactly 63 bytes is read, by both members, and its comment is answered")]
    public async Task A_name_at_the_limit_is_read()
    {
        var (catalog, database) = Catalog(2);

        var table = await catalog.TableCommentAsync(At);
        var column = await catalog.ColumnCommentAsync(At, At);

        Assert.Equal("a text", table);
        Assert.Equal("a text", column);
        Assert.Equal(2, database.Executed.Count);
    }

    [Fact(DisplayName = "the limit counts UTF-8 bytes: 32 two-byte letters are refused, 31 and one letter are read")]
    public async Task The_limit_counts_bytes()
    {
        var (catalog, database) = Catalog(2);

        var table = await Assert.ThrowsAsync<IdentifierTooLongException>(
            () => catalog.TableCommentAsync(MultibyteOver));
        var column = await Assert.ThrowsAsync<IdentifierTooLongException>(
            () => catalog.ColumnCommentAsync("docs", MultibyteOver));

        Assert.Equal(64, table.Bytes);
        Assert.Equal(64, column.Bytes);
        Assert.Equal(32, MultibyteOver.Length);
        Assert.Empty(database.Executed);
        Assert.Equal("a text", await catalog.TableCommentAsync(MultibyteAt));
        Assert.Equal("a text", await catalog.ColumnCommentAsync(MultibyteAt, MultibyteAt));
        Assert.Equal(2, database.Executed.Count);
    }

    [Fact(DisplayName = "a name over the limit that holds a NUL is refused for its text, by the parameter name")]
    public async Task The_text_defect_is_named_before_the_length()
    {
        var (catalog, database) = Catalog();
        var overlong = new string('t', 70) + "\0";

        var table = await Assert.ThrowsAsync<ArgumentException>(() => catalog.TableCommentAsync(overlong));
        var column = await Assert.ThrowsAsync<ArgumentException>(() => catalog.ColumnCommentAsync("docs", overlong));

        Assert.Equal("table", table.ParamName);
        Assert.Equal("column", column.ParamName);
        Assert.Empty(database.Executed);
    }

    [Fact(DisplayName = "an empty or missing name is still refused as before, not as a length")]
    public async Task An_empty_name_is_refused_as_before()
    {
        var (catalog, database) = Catalog();

        await Assert.ThrowsAsync<ArgumentException>(() => catalog.TableCommentAsync(""));
        await Assert.ThrowsAsync<ArgumentNullException>(() => catalog.ColumnCommentAsync("docs", null!));

        Assert.Empty(database.Executed);
    }

    [Fact(DisplayName = "the default refusal names the catalog, says to forward both members, and omits Capabilities")]
    public async Task The_default_refusal_wording()
    {
        ISchemaCatalog catalog = new Legacy();

        var table = await Assert.ThrowsAsync<NotSupportedException>(() => catalog.TableCommentAsync("docs"));
        var column = await Assert.ThrowsAsync<NotSupportedException>(() => catalog.ColumnCommentAsync("docs", "c"));

        Assert.Equal(table.Message, column.Message);
        Assert.Contains("Legacy", table.Message, StringComparison.Ordinal);
        Assert.Contains("TableCommentAsync and ColumnCommentAsync", table.Message, StringComparison.Ordinal);
        Assert.Contains("forward both", table.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("Capabilities", table.Message, StringComparison.Ordinal);
    }

    private sealed class Legacy : ISchemaCatalog
    {
        public Task<bool> TableExistsAsync(string table, CancellationToken ct = default) => Task.FromResult(true);

        public Task<CatalogView?> ViewAsync(string view, CancellationToken ct = default) =>
            Task.FromResult<CatalogView?>(null);

        public Task<IReadOnlyList<CatalogColumn>> ColumnsAsync(string table, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<CatalogColumn>>([]);

        public Task<IReadOnlyList<CatalogIndex>> IndexesAsync(string table, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<CatalogIndex>>([]);

        public Task<IReadOnlyList<CatalogForeignKey>> ForeignKeysAsync(string table, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<CatalogForeignKey>>([]);
    }
}
