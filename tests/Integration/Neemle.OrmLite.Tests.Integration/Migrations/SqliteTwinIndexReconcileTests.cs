// Adapted from the section 803 reviewer repros of the ORML-442 / F2 pass (SqliteReconcile found the stored index it
// compares a CREATE against with OrdinalIgnoreCase, a fold SQLite does not use for names).
using System.Data.Common;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

public sealed class SqliteTwinIndexReconcileTests
{
    private static OrmLiteOptions Options(SqliteFiles files) =>
        new() { Provider = "sqlite", Path = files.Path("twin_index.db") };

    private static (DbDataSource Source, ISqlProvider Provider) Open(SqliteFiles files) =>
        (SqliteProviderFactory.Instance.CreateDataSource(Options(files), DbLaneKind.Request),
            SqliteProviderFactory.Instance.CreateProvider(Options(files)));

    private static Node[] CreateTable() =>
    [
        new CreateTable("tw", NodeList.Of(
        [
            new ColumnDef("a", new TypeRef(ColumnType.Int64), false, true),
            new ColumnDef("w", new TypeRef(ColumnType.Text)),
        ])),
    ];

    private static NodeList Cols(string column) => NodeList.Of(new Node[] { new ColumnRef(column) });

    private static ReconcileIndexes Reconcile(string index) =>
        new([new ReconcileIndex(new CreateIndex(index, "tw", Cols("w")), Cols("w"))]);

    private static async Task<long> RowidAsync(DbDataSource source, string name)
    {
        await using var connection = await source.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT rowid FROM sqlite_schema WHERE type = 'index' AND name = @n";
        var parameter = command.CreateParameter();
        parameter.ParameterName = "@n";
        parameter.Value = name;
        command.Parameters.Add(parameter);
        var value = await command.ExecuteScalarAsync();
        return value is null || value is DBNull ? -1L : Convert.ToInt64(value);
    }

    [Fact(DisplayName = "SQLite: reconciling ix_É does not read the stored text of ix_é and drops no index")]
    public async Task Reconcile_does_not_drop_an_index_it_only_saw_through_the_twin()
    {
        using var files = new SqliteFiles();
        var (source, provider) = Open(files);
        await MigrationRunner.ApplyAsync(source, provider, CreateTable());
        await using (var setup = await source.OpenConnectionAsync())
            await SqliteFiles.ExecAsync(setup, "CREATE INDEX \"ix_é\" ON tw(\"a\")");

        await MigrationRunner.ApplyAsync(source, provider, [Reconcile("ix_É")]);

        Assert.NotEqual(-1L, await RowidAsync(source, "ix_é"));
        Assert.NotEqual(-1L, await RowidAsync(source, "ix_É"));
    }

    [Fact(DisplayName = "SQLite: reconciling ix_É that already stands as asked leaves it alone, ix_é declared first")]
    public async Task Reconcile_does_not_rebuild_the_index_it_was_asked_for()
    {
        using var files = new SqliteFiles();
        var (source, provider) = Open(files);
        await MigrationRunner.ApplyAsync(source, provider, CreateTable());
        await using (var setup = await source.OpenConnectionAsync())
            await SqliteFiles.ExecAsync(setup, "CREATE INDEX \"ix_é\" ON tw(\"a\")");
        await MigrationRunner.ApplyAsync(source, provider, [new CreateIndex("ix_É", "tw", Cols("w"))]);
        var before = await RowidAsync(source, "ix_É");
        Assert.NotEqual(-1L, before);

        await MigrationRunner.ApplyAsync(source, provider, [Reconcile("ix_É")]);

        Assert.Equal(before, await RowidAsync(source, "ix_É"));
    }
}
