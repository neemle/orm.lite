using Microsoft.Data.Sqlite;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Integration.Comments;

// ORML-283 on a real SQLite file: the provider stores no comment, so a comment op is refused by name, for the whole
// pending run, before any statement of any migration; the catalog reads null.
public sealed class SqliteCommentTests
{
    private static OrmLiteOptions Options(string path) =>
        new() { Provider = "sqlite", ConnectionString = "Data Source=" + path };

    private static System.Data.Common.DbDataSource Source(string path) =>
        SqliteProviderFactory.Instance.CreateDataSource(Options(path), DbLaneKind.Request);

    private static ISqlProvider Provider(string path) => SqliteProviderFactory.Instance.CreateProvider(Options(path));

    private static async Task<long> CountAsync(string path, string sql)
    {
        await using var connection = new SqliteConnection("Data Source=" + path + ";Pooling=False");
        await connection.OpenAsync();
        return Convert.ToInt64(await SqliteFiles.ScalarAsync(connection, sql));
    }

    private static Node CreateDocs(string name = "docs") =>
        new CreateTable(name, [new ColumnDef("id", new TypeRef(ColumnType.Int64), false, true), new ColumnDef("title", new TypeRef(ColumnType.Text))]);

    [Fact(DisplayName = "ApplyAsync of a unit that creates a table and then comments it is refused by name before any statement: the table does not exist")]
    public async Task Apply_is_refused_before_any_statement()
    {
        using var files = new SqliteFiles();
        var path = files.Path("apply.db");

        var refusal = await Assert.ThrowsAsync<CapabilityNotSupportedException>(
            () => MigrationRunner.ApplyAsync(Source(path), Provider(path), [CreateDocs(), new SetComment("docs", null, "x")]));

        Assert.Equal(Capability.ObjectComment, refusal.Capability);
        Assert.Equal("sqlite", refusal.Provider);
        Assert.Equal("SetComment", refusal.Node);
        Assert.Equal(0, await CountAsync(path, "SELECT count(*) FROM sqlite_master WHERE name = 'docs'"));
    }

    [Fact(DisplayName = "a run of two pending migrations whose second comments applies neither, writes no version row and leaves no table")]
    public async Task A_run_applies_neither_migration()
    {
        using var files = new SqliteFiles();
        var path = files.Path("run.db");
        var first = MigrationContribution.Of("0100_first", Reversibility.Reversible, [CreateDocs("first_table")]);
        var second = MigrationContribution.Of("0200_second", Reversibility.Reversible, [CreateDocs("second_table"), new SetComment("second_table", "title", "x")]);

        var refusal = await Assert.ThrowsAsync<CapabilityNotSupportedException>(
            () => MigrationRunner.RunAsync(Source(path), Provider(path), [first, second]));

        Assert.Equal(Capability.ObjectComment, refusal.Capability);
        Assert.Equal(0, await CountAsync(path, "SELECT count(*) FROM sqlite_master WHERE name IN ('first_table', 'second_table')"));
        Assert.Equal(0, await CountAsync(path, "SELECT count(*) FROM schema_migrations"));
    }

    [Fact(DisplayName = "the catalog reads null for the comment of an existing table and an existing column, and for a missing one")]
    public async Task The_catalog_reads_null()
    {
        using var files = new SqliteFiles();
        var path = files.Path("read.db");
        await MigrationRunner.ApplyAsync(Source(path), Provider(path), [CreateDocs()]);
        await using var connection = new SqliteConnection("Data Source=" + path + ";Pooling=False");
        await connection.OpenAsync();
        var catalog = Provider(path).CreateCatalog(connection);

        Assert.True(await catalog.TableExistsAsync("docs"));
        Assert.Null(await catalog.TableCommentAsync("docs"));
        Assert.Null(await catalog.ColumnCommentAsync("docs", "title"));
        Assert.Null(await catalog.TableCommentAsync("missing"));
        Assert.Null(await catalog.ColumnCommentAsync("docs", "missing"));
    }
}
