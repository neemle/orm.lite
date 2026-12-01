using System.Data.Common;
using System.Text.Json;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Npgsql;

namespace Neemle.OrmLite.Tests.Integration.Migrations;

// QA probe for ORML-289 (not part of the delivered head): keys the delivered Integration tests do not reach.
public sealed class QaProbe289Tests
{
    private static readonly string[] Keys =
    [
        "", "a.b", "$.a", "a[0]", "a\\", "\\'", "\\\\x", "a\\'b", "é中", "\"q\"", "Theme", "a b", "tab\there",
    ];

    private sealed class DocsTable : Migration
    {
        public override void Up(MigrationBuilder b) => b.CreateTable("docs", t => t
            .Column("id", ColumnType.Int64, false, true)
            .Column("doc", ColumnType.Json));
    }

    private sealed class KeyIndexes : Migration
    {
        public override void Up(MigrationBuilder b)
        {
            for (var i = 0; i < Keys.Length; i++)
                b.CreateIndex("ix_qa_" + i, "docs", IndexTerm.JsonKeyOf("doc", Keys[i]));
        }
    }

    private static readonly MigrationContribution Table = MigrationContribution.For<DocsTable>("0001_docs", Reversibility.Reversible, overridesDown: false);
    private static readonly MigrationContribution Idx = MigrationContribution.For<KeyIndexes>("0002_qa", Reversibility.Reversible, overridesDown: false);

    private static string Literal(string key) => "'" + key.Replace("'", "''") + "'";

    private static async Task RunKeysAsync(DbDataSource source, ISqlProvider provider, bool sqlite)
    {
        var s = new JsonKeyIndexScenario(source, provider, sqlite);
        await MigrationRunner.RunAsync(source, provider, [Table, Idx]);
        for (var i = 0; i < Keys.Length; i++)
        {
            await using (var c = await source.OpenConnectionAsync())
            await using (var cmd = c.CreateCommand())
            {
                var json = JsonSerializer.Serialize(new Dictionary<string, string> { [Keys[i]] = "v" + i });
                cmd.CommandText = "INSERT INTO docs (id, doc) VALUES (" + (100 + i) + ", '" + json.Replace("'", "''") + "')";
                await cmd.ExecuteNonQueryAsync();
            }
            var read = (sqlite ? "orm_json_text(doc, " + Literal(Keys[i]) + ")" : "(doc ->> " + Literal(Keys[i]) + ")") + " = 'v" + i + "'";
            Assert.Equal(1L, await s.ScalarAsync("SELECT count(*) FROM docs WHERE " + read));
            var plan = await s.PlanAsync("SELECT id FROM docs WHERE " + read);
            Assert.True(plan.Contains("ix_qa_" + i + "\n") || plan.Contains("ix_qa_" + i + " ") || plan.Contains("ix_qa_" + i + "\r") || plan.EndsWith("ix_qa_" + i) || plan.Contains("ix_qa_" + i + "\""),
                "index not used for key #" + i + " [" + Keys[i] + "]; plan: " + plan);
        }
        await MigrationRunner.RevertAsync(source, provider, Idx);
    }

    [Fact(DisplayName = "QA probe: path-like, backslash, empty and unicode keys are created, used and dropped on SQLite")]
    public async Task Keys_on_sqlite()
    {
        using var files = new SqliteFiles();
        var options = new OrmLiteOptions { Provider = "sqlite", Path = files.Path("qa.db") };
        var source = SqliteProviderFactory.Instance.CreateDataSource(options, DbLaneKind.Request);
        await RunKeysAsync(source, SqliteProviderFactory.Instance.CreateProvider(options), true);
    }

    [SkippableFact(DisplayName = "QA probe: path-like, backslash, empty and unicode keys are created, used and dropped on PostgreSQL")]
    public async Task Keys_on_postgres()
    {
        await using var server = PostgresServer.Require();
        await using var source = NpgsqlDataSource.Create(await server.CreateDatabaseAsync());
        await RunKeysAsync(source, PostgresProvider.Instance, false);
    }

    private static ReconcileIndexes Reconcile(string key) => new([new ReconcileIndex(
        new CreateIndex("ix_qa_rec", "docs", NodeList.Of([IndexTerm.JsonKeyOf("doc", key).ToNode()])),
        NodeList.Of([new ColumnRef("doc")]))]);

    [SkippableFact(DisplayName = "QA probe: reconcile of a key with a backslash and a quote is a no-op the second time on PostgreSQL")]
    public async Task Reconcile_backslash_on_postgres()
    {
        await using var server = PostgresServer.Require();
        await using var source = NpgsqlDataSource.Create(await server.CreateDatabaseAsync());
        await MigrationRunner.ApplyAsync(source, PostgresProvider.Instance, [new CreateTable("docs", [new ColumnDef("doc", new TypeRef(ColumnType.Json))])]);
        var s = new JsonKeyIndexScenario(source, PostgresProvider.Instance, false);
        foreach (var key in new[] { "a\\b'c", "\\", "x\\'$orm$", "tail\\" })
        {
            await MigrationRunner.ApplyAsync(source, PostgresProvider.Instance, [Reconcile(key)]);
            var oid = await s.ScalarAsync("SELECT oid::bigint FROM pg_class WHERE relname = 'ix_qa_rec'");
            var def = await s.DefinitionAsync("ix_qa_rec");
            await MigrationRunner.ApplyAsync(source, PostgresProvider.Instance, [Reconcile(key)]);
            Assert.Equal(oid, await s.ScalarAsync("SELECT oid::bigint FROM pg_class WHERE relname = 'ix_qa_rec'"));
            Assert.Equal(def, await s.DefinitionAsync("ix_qa_rec"));
        }
    }

    [Fact(DisplayName = "QA probe: reconcile of a key with a backslash and a newline runs twice on SQLite")]
    public async Task Reconcile_backslash_on_sqlite()
    {
        using var files = new SqliteFiles();
        var options = new OrmLiteOptions { Provider = "sqlite", Path = files.Path("qarec.db") };
        var source = SqliteProviderFactory.Instance.CreateDataSource(options, DbLaneKind.Request);
        var provider = SqliteProviderFactory.Instance.CreateProvider(options);
        await MigrationRunner.ApplyAsync(source, provider, [new CreateTable("docs", [new ColumnDef("doc", new TypeRef(ColumnType.Json))])]);
        var s = new JsonKeyIndexScenario(source, provider, true);
        foreach (var key in new[] { "a\\b'c", "line\nbreak", "tail\\", "é" })
        {
            await MigrationRunner.ApplyAsync(source, provider, [Reconcile(key)]);
            var def = await s.DefinitionAsync("ix_qa_rec");
            await MigrationRunner.ApplyAsync(source, provider, [Reconcile(key)]);
            Assert.Equal(def, await s.DefinitionAsync("ix_qa_rec"));
            Assert.Contains(key.Replace("'", "''"), def);
        }
    }

    private static CreateIndex Gin(params IndexTerm[] terms) =>
        new("ix_qa_gin", "docs", NodeList.Of(terms.Select(t => t.ToNode())))
        { Method = IndexMethod.Inverted(InvertedOperatorClass.JsonPathContainment) };

    [SkippableFact(DisplayName = "QA probe: the engine, not the library, refuses DESC and NULLS on an inverted term; an explicit ascending term is written without ASC and is accepted")]
    public async Task Inverted_order_words_on_postgres()
    {
        await using var server = PostgresServer.Require();
        await using var source = NpgsqlDataSource.Create(await server.CreateDatabaseAsync());
        await MigrationRunner.ApplyAsync(source, PostgresProvider.Instance, [new CreateTable("docs", [new ColumnDef("doc", new TypeRef(ColumnType.Json))])]);
        var s = new JsonKeyIndexScenario(source, PostgresProvider.Instance, false);

        await MigrationRunner.ApplyAsync(source, PostgresProvider.Instance, [Gin(IndexTerm.Asc("doc"))]);
        Assert.Contains("jsonb_path_ops", await s.DefinitionAsync("ix_qa_gin"));
        await MigrationRunner.ApplyAsync(source, PostgresProvider.Instance, [new DropIndex("ix_qa_gin")]);

        foreach (var term in new[] { IndexTerm.Desc("doc"), IndexTerm.Asc("doc").NullsFirst(), IndexTerm.Asc("doc").NullsLast() })
        {
            var error = await Record.ExceptionAsync(() => MigrationRunner.ApplyAsync(source, PostgresProvider.Instance, [Gin(term)]));
            var pg = Assert.IsType<PostgresException>(Unwrap(error));
            Assert.Contains("gin", pg.MessageText);
            Assert.Null(await s.DefinitionAsync("ix_qa_gin"));
        }
    }

    private static Exception? Unwrap(Exception? error)
    {
        for (var e = error; e is not null; e = e.InnerException)
            if (e is PostgresException) return e;
        return error;
    }

    [Fact(DisplayName = "QA probe: SQLite typed JSON-key indexes agree with a scan for numbers, strings, flags and nulls")]
    public async Task Typed_semantics_on_sqlite()
    {
        using var files = new SqliteFiles();
        var options = new OrmLiteOptions { Provider = "sqlite", Path = files.Path("qatyped.db") };
        var source = SqliteProviderFactory.Instance.CreateDataSource(options, DbLaneKind.Request);
        var provider = SqliteProviderFactory.Instance.CreateProvider(options);
        var s = new JsonKeyIndexScenario(source, provider, true);
        await MigrationRunner.ApplyAsync(source, provider, [new CreateTable("docs", [new ColumnDef("id", new TypeRef(ColumnType.Int64), false, true), new ColumnDef("doc", new TypeRef(ColumnType.Json))])]);
        var docs = new[] { "{\"s\":3}", "{\"s\":\"3\"}", "{\"s\":3.0}", "{\"s\":3.5}", "{\"s\":true}", "{\"s\":\"true\"}", "{\"s\":null}", "{}", "{\"s\":\"abc\"}", "{\"s\":1e0}" };
        for (var i = 0; i < docs.Length; i++)
            await using (var c = await source.OpenConnectionAsync())
            await using (var cmd = c.CreateCommand())
            {
                cmd.CommandText = "INSERT INTO docs (id, doc) VALUES (" + i + ", '" + docs[i] + "')";
                await cmd.ExecuteNonQueryAsync();
            }
        var read = new[] { "orm_json_number(orm_json_text(doc, 's')) = 3", "orm_json_number(orm_json_text(doc, 's')) = 1", "orm_json_boolean(orm_json_text(doc, 's')) = 1", "orm_json_boolean(orm_json_text(doc, 's')) = 0" };
        var before = new List<long>();
        foreach (var r in read) before.Add(await s.ScalarAsync("SELECT count(*) FROM docs WHERE " + r));
        await MigrationRunner.ApplyAsync(source, provider,
            [new CreateIndex("ix_n", "docs", NodeList.Of([IndexTerm.JsonKeyOf("doc", "s", JsonValueOrder.Number).ToNode()])),
             new CreateIndex("ix_b", "docs", NodeList.Of([IndexTerm.JsonKeyOf("doc", "s", JsonValueOrder.Boolean).ToNode()]))]);
        for (var i = 0; i < read.Length; i++)
            Assert.Equal(before[i], await s.ScalarAsync("SELECT count(*) FROM docs WHERE " + read[i]));
        Assert.Contains("ix_n", await s.PlanAsync("SELECT id FROM docs WHERE " + read[0]));
        Assert.Contains("ix_b", await s.PlanAsync("SELECT id FROM docs WHERE " + read[2]));
        // observed counts, recorded in the failure message of the next assertion
        Assert.True(before.Count == 4, string.Join(",", before));
    }

    private sealed class RefusedTyped : Migration
    {
        public override void Up(MigrationBuilder b) => b.CreateIndex("ix_qa_n", "docs", IndexTerm.JsonKeyOf("doc", "s", JsonValueOrder.Number));
    }

    private sealed class RefusedInverted : Migration
    {
        public override void Up(MigrationBuilder b) => b.CreateIndex("ix_qa_i", "docs", IndexMethod.Inverted(InvertedOperatorClass.JsonPathContainment), "doc");
    }

    [SkippableFact(DisplayName = "QA probe: with several pending versions a typed JSON-key index later in the list refuses before the earlier versions run on PostgreSQL")]
    public async Task Several_pending_refused_on_postgres()
    {
        await using var server = PostgresServer.Require();
        await using var source = NpgsqlDataSource.Create(await server.CreateDatabaseAsync());
        var late = MigrationContribution.For<RefusedTyped>("0003_late", Reversibility.Reversible, overridesDown: false);
        var error = await Record.ExceptionAsync(() => MigrationRunner.RunAsync(source, PostgresProvider.Instance, [Table, Idx, late]));
        var refusal = Assert.IsType<CapabilityNotSupportedException>(error);
        Assert.Equal(Capability.TypedJsonKeyIndex, refusal.Capability);
        var s = new JsonKeyIndexScenario(source, PostgresProvider.Instance, false);
        Assert.Equal(0L, await s.ScalarAsync("SELECT count(*) FROM pg_tables WHERE tablename = 'docs'"));
        Assert.Equal(0L, await s.ScalarAsync("SELECT count(*) FROM schema_migrations"));
    }

    [Fact(DisplayName = "QA probe: with several pending versions an inverted index later in the list refuses before the earlier versions run on SQLite")]
    public async Task Several_pending_refused_on_sqlite()
    {
        using var files = new SqliteFiles();
        var options = new OrmLiteOptions { Provider = "sqlite", Path = files.Path("qasev.db") };
        var source = SqliteProviderFactory.Instance.CreateDataSource(options, DbLaneKind.Request);
        var provider = SqliteProviderFactory.Instance.CreateProvider(options);
        var late = MigrationContribution.For<RefusedInverted>("0003_late", Reversibility.Reversible, overridesDown: false);
        var error = await Record.ExceptionAsync(() => MigrationRunner.RunAsync(source, provider, [Table, Idx, late]));
        var refusal = Assert.IsType<CapabilityNotSupportedException>(error);
        Assert.Equal(Capability.InvertedIndex, refusal.Capability);
        var s = new JsonKeyIndexScenario(source, provider, true);
        Assert.Equal(0L, await s.ScalarAsync("SELECT count(*) FROM sqlite_master WHERE name = 'docs'"));
        Assert.Equal(0L, await s.ScalarAsync("SELECT count(*) FROM schema_migrations"));
    }
}
