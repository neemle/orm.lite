using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Npgsql;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

// ORML-289 on a real PostgreSQL: the JSON-key text index is created and used and the typed ones are refused by name; the
// jsonb_path_ops index is created, listed and used by a containment read; the trigram class fails with the server's own
// error because the CI image has no pg_trgm; a reconcile creates, keeps and replaces a JSON-key term and a changed method.
public sealed class PostgresJsonKeyIndexTests
{
    private static readonly IndexMethod Json = IndexMethod.Inverted(InvertedOperatorClass.JsonPathContainment);

    [SkippableFact(DisplayName = "JSON-key indexes are created, listed, used by a literal-key read and dropped on PostgreSQL, the typed ones are refused by name, and the odd keys are plain characters")]
    public async Task Json_key_indexes_on_postgres()
    {
        await using var server = PostgresServer.Require();
        await using var source = NpgsqlDataSource.Create(await server.CreateDatabaseAsync());

        await new JsonKeyIndexScenario(source, PostgresProvider.Instance, sqlite: false).RunAsync();
    }

    private sealed class InvertedTable : Migration
    {
        public override void Up(MigrationBuilder b) => b
            .CreateTable("docs", t => t
                .Column("id", ColumnType.Int64, false, true)
                .Column("doc", ColumnType.Json)
                .Column("other", ColumnType.Json))
            .CreateIndex("ix_docs_all", "docs", Json, "doc")
            .CreateIndex("ix_docs_two", "docs", Json, "doc", "other")
            .CreateIndex("ix_docs_key", "docs", Json, IndexTerm.JsonKeyOf("doc", "k"));
    }

    [SkippableFact(DisplayName = "a JSON-key text term under the JSON path class is refused by the engine, unchanged, and the unit is rolled back")]
    public async Task Jsonb_path_ops_on_postgres()
    {
        await using var server = PostgresServer.Require();
        await using var source = NpgsqlDataSource.Create(await server.CreateDatabaseAsync());
        var unit = MigrationContribution.For<InvertedTable>("0001_inverted", Reversibility.Reversible, overridesDown: false);

        var scenario = new JsonKeyIndexScenario(source, PostgresProvider.Instance, sqlite: false);
        // The text term under a JSON path class is refused by the engine, unchanged: the key read is text.
        var refusal = await Record.ExceptionAsync(() => MigrationRunner.RunAsync(source, PostgresProvider.Instance, [unit]));
        var error = Assert.IsType<PostgresException>(Unwrap(refusal));
        Assert.Contains("jsonb_path_ops", error.MessageText);
        Assert.Contains("text", error.MessageText);
        Assert.NotNull(await Record.ExceptionAsync(() => scenario.ScalarAsync("SELECT count(*) FROM docs")));
    }

    private sealed class DocsTwoColumns : Migration
    {
        public override void Up(MigrationBuilder b) => b
            .CreateTable("docs", t => t
                .Column("id", ColumnType.Int64, false, true)
                .Column("doc", ColumnType.Json)
                .Column("other", ColumnType.Json))
            .CreateIndex("ix_docs_all", "docs", Json, "doc")
            .CreateIndex("ix_docs_two", "docs", Json, "doc", "other");
    }

    [SkippableFact(DisplayName = "the jsonb_path_ops indexes are listed with USING gin and the class, a containment read plans an index scan, creating twice is a no-op and the revert drops them")]
    public async Task Inverted_indexes_on_postgres()
    {
        await using var server = PostgresServer.Require();
        await using var source = NpgsqlDataSource.Create(await server.CreateDatabaseAsync());
        var unit = MigrationContribution.For<DocsTwoColumns>("0001_docs", Reversibility.Reversible, overridesDown: false);
        var scenario = new JsonKeyIndexScenario(source, PostgresProvider.Instance, sqlite: false);

        await MigrationRunner.RunAsync(source, PostgresProvider.Instance, [unit]);

        Assert.Contains("USING gin", await scenario.DefinitionAsync("ix_docs_all"));
        Assert.Contains("jsonb_path_ops", await scenario.DefinitionAsync("ix_docs_all"));
        var two = await scenario.DefinitionAsync("ix_docs_two");
        Assert.Contains("doc jsonb_path_ops", two);
        Assert.Contains("other jsonb_path_ops", two);
        var plan = await scenario.PlanAsync("SELECT id FROM docs WHERE doc @> '{\"a\":1}'");
        Assert.Contains("Index Scan", plan);
        await MigrationRunner.ApplyAsync(source, PostgresProvider.Instance,
            [new CreateIndex("ix_docs_all", "docs", NodeList.Of([new ColumnRef("doc")])) { Method = Json }]);
        Assert.Equal(1L, await scenario.ScalarAsync("SELECT count(*) FROM pg_indexes WHERE indexname = 'ix_docs_all'"));

        await MigrationRunner.RevertAsync(source, PostgresProvider.Instance, unit);

        Assert.Null(await scenario.DefinitionAsync("ix_docs_all"));
        Assert.Null(await scenario.DefinitionAsync("ix_docs_two"));
    }

    private sealed class TrigramUnit : Migration
    {
        public override void Up(MigrationBuilder b) => b
            .CreateTable("marker", t => t.Column("x", ColumnType.Text))
            .CreateIndex("ix_marker", "marker", IndexMethod.Inverted(InvertedOperatorClass.TrigramText), "x");
    }

    // The CI image has no pg_trgm, so a trigram index is proved by the server's own refusal of the class the library wrote: its
    // message names gin_trgm_ops (a wrong class name would be named instead), and the unit's earlier statements are rolled back.
    [SkippableFact(DisplayName = "a trigram index without pg_trgm fails with the server's own error naming gin_trgm_ops and rolls back the unit")]
    public async Task Trigram_without_extension_on_postgres()
    {
        await using var server = PostgresServer.Require();
        await using var source = NpgsqlDataSource.Create(await server.CreateDatabaseAsync());
        var unit = MigrationContribution.For<TrigramUnit>("0001_trigram", Reversibility.Reversible, overridesDown: false);
        var scenario = new JsonKeyIndexScenario(source, PostgresProvider.Instance, sqlite: false);

        var refusal = await Record.ExceptionAsync(() => MigrationRunner.RunAsync(source, PostgresProvider.Instance, [unit]));

        var error = Assert.IsType<PostgresException>(Unwrap(refusal));
        Assert.Equal("42704", error.SqlState);
        Assert.Contains("gin_trgm_ops", error.MessageText);
        Assert.NotNull(await Record.ExceptionAsync(() => scenario.ScalarAsync("SELECT count(*) FROM marker")));
        Assert.Equal(0L, await scenario.ScalarAsync("SELECT count(*) FROM schema_migrations WHERE version = '0001_trigram'"));
    }

    [SkippableFact(DisplayName = "a reconcile of a JSON-key term whose key holds a quote and a dollar tag creates it, keeps it and replaces it, and a changed method is replaced")]
    public async Task Reconcile_on_postgres()
    {
        await using var server = PostgresServer.Require();
        await using var source = NpgsqlDataSource.Create(await server.CreateDatabaseAsync());
        await MigrationRunner.ApplyAsync(source, PostgresProvider.Instance,
            [new CreateTable("docs", [new ColumnDef("doc", new TypeRef(ColumnType.Json))])]);
        var reconcile = new ReconcileJsonKey(source, PostgresProvider.Instance, sqlite: false);

        await reconcile.RunAsync();
        await reconcile.MethodDriftAsync();
    }

    private static Exception? Unwrap(Exception? error)
    {
        for (var e = error; e is not null; e = e.InnerException)
            if (e is PostgresException) return e;
        return error;
    }
}
