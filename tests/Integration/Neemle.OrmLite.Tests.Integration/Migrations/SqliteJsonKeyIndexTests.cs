using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

// ORML-289 on real SQLite: the JSON-key indexes (text, number, flag) are created and used, a key with odd characters is one
// literal, the inverted index is refused by name, and a reconcile of a JSON-key term creates, keeps and replaces it.
public sealed class SqliteJsonKeyIndexTests
{
    private static (SqliteFiles Files, System.Data.Common.DbDataSource Source, ISqlProvider Provider) Open(string name)
    {
        var files = new SqliteFiles();
        var options = new OrmLiteOptions { Provider = "sqlite", Path = files.Path(name) };
        return (files, SqliteProviderFactory.Instance.CreateDataSource(options, DbLaneKind.Request),
            SqliteProviderFactory.Instance.CreateProvider(options));
    }

    [Fact(DisplayName = "JSON-key indexes are created, listed, used by a literal-key read and dropped by the revert on SQLite, and the odd keys are plain characters")]
    public async Task Json_key_indexes_on_sqlite()
    {
        var (files, source, provider) = Open("jsonkey.db");
        using var _ = files;

        await new JsonKeyIndexScenario(source, provider, sqlite: true).RunAsync();
    }

    private sealed class InvertedUnit : Migration
    {
        public override void Up(MigrationBuilder b) => b
            .CreateTable("marker", t => t.Column("x", ColumnType.Text))
            .CreateIndex("ix_marker", "marker", IndexMethod.Inverted(InvertedOperatorClass.TrigramText), "x");
    }

    [Fact(DisplayName = "an inverted index is refused by name on SQLite before any statement of the unit runs")]
    public async Task Inverted_is_refused_on_sqlite()
    {
        var (files, source, provider) = Open("inverted.db");
        using var _ = files;
        var unit = MigrationContribution.For<InvertedUnit>("0001_inverted", Reversibility.Reversible, overridesDown: false);

        var refusal = await Record.ExceptionAsync(() => MigrationRunner.RunAsync(source, provider, [unit]));

        var error = Assert.IsType<CapabilityNotSupportedException>(refusal);
        Assert.Equal(Capability.InvertedIndex, error.Capability);
        Assert.Equal("sqlite", error.Provider);
        var scenario = new JsonKeyIndexScenario(source, provider, sqlite: true);
        Assert.NotNull(await Record.ExceptionAsync(() => scenario.ScalarAsync("SELECT count(*) FROM marker")));
        Assert.Equal(0L, await scenario.ScalarAsync("SELECT count(*) FROM schema_migrations WHERE version = '0001_inverted'"));
    }

    [Fact(DisplayName = "a reconcile of a JSON-key term whose key holds a quote and a dollar tag creates it, keeps it and replaces it when the key changes")]
    public async Task Reconcile_json_key_on_sqlite()
    {
        var (files, source, provider) = Open("reconcile.db");
        using var _ = files;
        await MigrationRunner.ApplyAsync(source, provider, [new CreateTable("docs", [new ColumnDef("doc", new TypeRef(ColumnType.Json))])]);

        await new ReconcileJsonKey(source, provider, sqlite: true).RunAsync();
    }
}
