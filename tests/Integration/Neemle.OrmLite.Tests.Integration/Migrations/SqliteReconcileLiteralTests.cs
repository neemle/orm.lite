using System.Data.Common;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

// ORML-353 (D1): the SQLite reconcile compares the stored index text with the rendered one as tokens. An index that
// stands as declared is left alone however its literal reads (spaces, a newline, the words IF NOT EXISTS) and however
// the stored text is spaced; an index that differs in its uniqueness or in a literal is dropped and created again. A
// second run changes nothing.
public sealed class SqliteReconcileLiteralTests
{
    private const string Index = "uq";

    private static (DbDataSource Source, ISqlProvider Provider) Open(SqliteFiles files)
    {
        var options = new OrmLiteOptions { Provider = "sqlite", Path = files.Path("reconcile_literal.db") };
        return (SqliteProviderFactory.Instance.CreateDataSource(options, DbLaneKind.Request),
            SqliteProviderFactory.Instance.CreateProvider(options));
    }

    private static NodeList Columns(params string[] names) =>
        NodeList.Of(names.Select(n => (Node)new ColumnRef(n)).ToArray());

    private static ReconcileIndexes Reconcile(ISqlProvider provider, bool unique, string status)
    {
        string[] key = ["email"];
        var filter = IndexCondition.Of("status", IndexFilterOp.Equal, status);
        var builder = new MigrationBuilder(provider);
        builder = unique
            ? builder.CreateUniqueIndex(Index, "members", key, filter)
            : builder.CreateIndex(Index, "members", key, filter);
        var create = Assert.IsType<CreateIndex>(Assert.Single(builder.Nodes));
        return new([new ReconcileIndex(create, Columns("email", "status"))]);
    }

    private static async Task SetUpAsync(DbDataSource source, ISqlProvider provider) =>
        await MigrationRunner.ApplyAsync(source, provider, [new CreateTable("members", NodeList.Of(
        [
            new ColumnDef("email", new TypeRef(ColumnType.Text), false),
            new ColumnDef("status", new TypeRef(ColumnType.Text), false),
        ]))]);

    // A dropped index gives its row to the next one created, so one more index is added: a rebuilt one moves.
    private static async Task AddLaterIndexAsync(DbDataSource source)
    {
        await using var connection = await source.OpenConnectionAsync();
        await SqliteFiles.ExecAsync(connection, "CREATE INDEX later ON members(status)");
    }

    private static async Task<long> RowidAsync(DbDataSource source)
    {
        await using var connection = await source.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT rowid FROM sqlite_schema WHERE type = 'index' AND name = '" + Index + "'";
        var value = await command.ExecuteScalarAsync();
        return value is null || value is DBNull ? -1L : Convert.ToInt64(value);
    }

    [Theory(DisplayName = "an index as declared is not rebuilt by a second reconcile, whatever its literal")]
    [InlineData("a  b")]
    [InlineData("a\nb")]
    [InlineData("a IF NOT EXISTS b")]
    [InlineData("it's")]
    [InlineData("")]
    public async Task A_second_reconcile_changes_nothing(string status)
    {
        using var files = new SqliteFiles();
        var (source, provider) = Open(files);
        await SetUpAsync(source, provider);

        await MigrationRunner.ApplyAsync(source, provider, [Reconcile(provider, true, status)]);
        await AddLaterIndexAsync(source);
        var first = await RowidAsync(source);
        await MigrationRunner.ApplyAsync(source, provider, [Reconcile(provider, true, status)]);

        Assert.NotEqual(-1L, first);
        Assert.Equal(first, await RowidAsync(source));
    }

    [Fact(DisplayName = "an index another tool wrote with its own spacing and without IF NOT EXISTS is not rebuilt")]
    public async Task A_stored_text_with_other_spacing_is_left_alone()
    {
        using var files = new SqliteFiles();
        var (source, provider) = Open(files);
        await SetUpAsync(source, provider);
        await using (var setup = await source.OpenConnectionAsync())
            await SqliteFiles.ExecAsync(
                setup, "CREATE UNIQUE INDEX \"uq\" ON \"members\"(\"email\")\n  WHERE \"status\"='a  b'");
        await AddLaterIndexAsync(source);
        var before = await RowidAsync(source);

        await MigrationRunner.ApplyAsync(source, provider, [Reconcile(provider, true, "a  b")]);

        Assert.Equal(before, await RowidAsync(source));
    }

    [Theory(DisplayName = "an index that differs in its uniqueness or in a literal is replaced")]
    [InlineData(false, "a")]
    [InlineData(true, "b")]
    [InlineData(true, "a ")]
    public async Task A_different_index_is_replaced(bool unique, string status)
    {
        using var files = new SqliteFiles();
        var (source, provider) = Open(files);
        await SetUpAsync(source, provider);
        await MigrationRunner.ApplyAsync(source, provider, [Reconcile(provider, true, "a")]);
        await AddLaterIndexAsync(source);
        var before = await RowidAsync(source);

        await MigrationRunner.ApplyAsync(source, provider, [Reconcile(provider, unique, status)]);

        var after = await RowidAsync(source);
        Assert.NotEqual(-1L, after);
        Assert.NotEqual(before, after);
    }
}
