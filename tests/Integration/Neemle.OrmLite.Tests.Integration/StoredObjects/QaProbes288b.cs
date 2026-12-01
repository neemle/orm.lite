using System.Data.Common;
using System.Reflection;
using Microsoft.Data.Sqlite;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Npgsql;

namespace Neemle.OrmLite.Tests.Integration.StoredObjects;

// QA scratch probes for ORML-288 delta 60ba6220. Never for merge.
public sealed class QaProbes288b
{
    private sealed class P(SqliteFiles files, string name)
        : StoredObjectsScenario(Src(files, name), Prov(files, name), () => new SqliteConnection("Data Source=" + files.Path(name) + ";Pooling=False"))
    {
        protected override IReadOnlyList<Node> OwnedDrops { get; } = [];
        protected override IReadOnlyList<string> OwnedTriggers { get; } = [];
        protected override Task CreateTriggerAsync(string table, string trigger) =>
            ExecAsync($"CREATE TRIGGER \"{trigger.Replace("\"", "\"\"")}\" AFTER INSERT ON \"{table}\" BEGIN SELECT 1; END");
        protected override string TriggerCountSql(string trigger) =>
            $"SELECT count(*) FROM sqlite_schema WHERE type = 'trigger' AND name = '{trigger.Replace("'", "''")}'";
        protected override string TableCountSql(string table) =>
            $"SELECT count(*) FROM sqlite_schema WHERE type = 'table' AND name = '{table}'";
        public Task Apply(params Node[] ops) => ApplyAsync(ops);
        public Task<long> Cnt(string sql) => CountAsync(sql);
        public Task Exec(string sql) => ExecAsync(sql);
        public Task<long> Trg(string name) => TriggersAsync(name);
        public Task NewTrigger(string table, string trigger) => CreateTriggerAsync(table, trigger);
        public CreateTable T(string n) => Table(n);
        public Task Run(string sql) => RunAsync(sql);
        public static RawSql Raw(string sql) => new("sqlite", sql);
    }

    private static OrmLiteOptions Opt(SqliteFiles f, string n) => new() { Provider = "sqlite", Path = f.Path(n) };
    private static DbDataSource Src(SqliteFiles f, string n) => SqliteProviderFactory.Instance.CreateDataSource(Opt(f, n), DbLaneKind.Request);
    private static ISqlProvider Prov(SqliteFiles f, string n) => SqliteProviderFactory.Instance.CreateProvider(Opt(f, n));

    [Fact]
    public async Task Temp_variants()
    {
        using var f = new SqliteFiles();
        var p = new P(f, "t.db");
        await p.Apply(p.T("a"), p.T("b"));
        await p.NewTrigger("a", "tr_same");
        // A1: TEMP trigger of the same name on another table; main trigger of the stated table is dropped, TEMP survives.
        await p.Apply(
            P.Raw("CREATE TEMP TRIGGER \"tr_same\" AFTER INSERT ON \"b\" BEGIN SELECT 1; END"),
            new DropTrigger("a", "tr_same", false),
            P.Raw("CREATE TABLE probe_a1 AS SELECT count(*) AS n FROM sqlite_temp_schema WHERE type = 'trigger' AND name = 'tr_same'"));
        Assert.Equal(0L, await p.Trg("tr_same"));
        Assert.Equal(1L, await p.Cnt("SELECT n FROM probe_a1"));
        // A2: TEMP trigger on the stated table, none in main: ifExists no-op, TEMP survives; ifExists false fails.
        await p.Apply(
            P.Raw("CREATE TEMP TRIGGER IF NOT EXISTS \"tr_t\" AFTER INSERT ON \"a\" BEGIN SELECT 1; END"),
            new DropTrigger("a", "tr_t"),
            P.Raw("CREATE TABLE probe_a2 AS SELECT count(*) AS n FROM sqlite_temp_schema WHERE type = 'trigger' AND name = 'tr_t'"));
        Assert.Equal(1L, await p.Cnt("SELECT n FROM probe_a2"));
        await Assert.ThrowsAsync<InvalidOperationException>(() => p.Apply(
            P.Raw("CREATE TEMP TRIGGER IF NOT EXISTS \"tr_t\" AFTER INSERT ON \"a\" BEGIN SELECT 1; END"),
            new DropTrigger("a", "tr_t", false)));
        // A3: a TEMP table named like the main table does not confuse the main catalogue read.
        await p.NewTrigger("a", "tr_a3");
        await p.Apply(P.Raw("CREATE TEMP TABLE IF NOT EXISTS \"a\" (x int)"), new DropTrigger("a", "tr_a3", false));
        Assert.Equal(0L, await p.Trg("tr_a3"));
    }

    [Fact]
    public async Task Case_nonascii_and_quoting()
    {
        using var f = new SqliteFiles();
        var p = new P(f, "c.db");
        await p.Apply(p.T("Tbl"), p.T("ñt"), p.T("Ñt"), p.T("victim"));
        await p.NewTrigger("Tbl", "Tr_Mixed");
        await p.Apply(new DropTrigger("tBL", "TR_MIXED", false));
        Assert.Equal(0L, await p.Cnt("SELECT count(*) FROM sqlite_schema WHERE type='trigger' AND name='Tr_Mixed'"));

        await p.NewTrigger("ñt", "tr_ñ");
        await p.NewTrigger("Ñt", "tr_Ñ");
        await Assert.ThrowsAsync<InvalidOperationException>(() => p.Apply(new DropTrigger("Ñt", "tr_ñ", false)));
        await Assert.ThrowsAsync<InvalidOperationException>(() => p.Apply(new DropTrigger("ñt", "tr_Ñ", false)));
        await p.Apply(new DropTrigger("Ñt", "tr_ñ"));
        Assert.Equal(2L, await p.Cnt("SELECT count(*) FROM sqlite_schema WHERE type='trigger' AND name IN ('tr_ñ','tr_Ñ')"));
        await p.Apply(new DropTrigger("ñt", "tr_ñ", false));
        Assert.Equal(1L, await p.Cnt("SELECT count(*) FROM sqlite_schema WHERE type='trigger' AND name IN ('tr_ñ','tr_Ñ')"));

        foreach (var n in new[] { "q\"1", "q]2", "q'3", "q 4", "q;5", "q`6", "q--7", "q\"; DROP TABLE victim; --", "[bracket]", "q/*8*/" })
        {
            await p.NewTrigger("victim", n);
            await p.Apply(new DropTrigger("victim", n, false));
            Assert.Equal(0L, await p.Cnt($"SELECT count(*) FROM sqlite_schema WHERE type='trigger' AND name = '{n.Replace("'", "''")}'"));
        }
        await p.Apply(new DropTrigger("victim", "x\"; DROP TABLE victim; --"));
        Assert.Equal(1L, await p.Cnt("SELECT count(*) FROM sqlite_schema WHERE type='table' AND name='victim'"));
    }

    [Fact]
    public async Task History_names_and_lookalikes()
    {
        using var f = new SqliteFiles();
        var p = new P(f, "h.db");
        await p.Apply(p.T("orders"));
        await p.Apply(RowHistoryDdl.Install([new RowHistoryTable("orders", "id", "deleted_at", "", [])]));
        await p.Run($"INSERT INTO orders (id, note) VALUES ('{Guid.NewGuid()}', 'a')");
        foreach (var drop in new Node[]
                 {
                     new DropTrigger("ORDERS", "ORM_HISTORY_ORDERS_U", false), new DropTrigger("orders", "orm_history_ordErs_d"),
                     new Script([new DropTrigger("Orders", "orm_history_orders_u")]),
                 })
            await Assert.ThrowsAsync<LibraryOwnedObjectException>(() => p.Apply(p.T("late"), drop));
        // Not the same trigger for SQLite: long s, trailing space, dotless i.
        await p.Apply(new DropTrigger("orders", "orm_history_orderſ_u"));
        await p.Apply(new DropTrigger("orders", "orm_history_orders_u "));
        await p.Apply(new DropTrigger("orders", "orm_hıstory_orders_u"));
        await p.NewTrigger("orders", "orm_history_orderſ_u");
        await p.Apply(new DropTrigger("orders", "orm_history_orderſ_u", false));
        Assert.Equal(0L, await p.Cnt("SELECT count(*) FROM sqlite_schema WHERE type='trigger' AND name = 'orm_history_orderſ_u'"));
        Assert.Equal(2L, await p.Cnt("SELECT count(*) FROM sqlite_schema WHERE type='trigger' AND name LIKE 'orm_history_orders_%'"));
        await p.Run("UPDATE orders SET note = 'b'");
        Assert.Equal(1L, await p.Cnt("SELECT count(*) FROM row_history"));
        Assert.Equal(0L, await p.Cnt("SELECT count(*) FROM sqlite_schema WHERE type='table' AND name='late'"));
    }

    [Fact]
    public async Task Same_equals_sqlite_nocase()
    {
        using var f = new SqliteFiles();
        var p = new P(f, "z.db");
        var same = typeof(SqliteProvider).Assembly.GetType("Neemle.OrmLite.Sqlite.SqliteNames")!
            .GetMethod("Same", BindingFlags.Static | BindingFlags.NonPublic)!;
        string[] alphabet = ["a", "A", "z", "Z", "_", "1", "é", "É", "ß", "ſ", "K", "k", "K", "ı", "İ", "i", "I", "Å", "Å", "å", "😀", "é"];
        var rnd = new Random(42);
        var mismatches = new List<string>();
        for (var i = 0; i < 600; i++)
        {
            string Make() { var n = rnd.Next(1, 4); return string.Concat(Enumerable.Range(0, n).Select(_ => alphabet[rnd.Next(alphabet.Length)])); }
            var l = Make();
            var r = rnd.Next(3) == 0 ? l : Make();
            var mine = (bool)same.Invoke(null, [l, r])!;
            await using var c = new SqliteConnection("Data Source=" + f.Path("z.db") + ";Pooling=False");
            await c.OpenAsync();
            await using var cmd = c.CreateCommand();
            cmd.CommandText = "SELECT $l = $r COLLATE NOCASE";
            cmd.Parameters.AddWithValue("$l", l);
            cmd.Parameters.AddWithValue("$r", r);
            var theirs = Convert.ToInt64(await cmd.ExecuteScalarAsync()) == 1;
            if (mine != theirs) mismatches.Add($"{string.Join(",", l.Select(ch => ((int)ch).ToString("X")))} vs {string.Join(",", r.Select(ch => ((int)ch).ToString("X")))}: Same={mine} NOCASE={theirs}");
        }
        Assert.Empty(mismatches);
    }

    private sealed class PgWrap(ISqlProvider inner) : ISqlProvider
    {
        public string Id => inner.Id;
        public CapabilitySet Capabilities => inner.Capabilities;
        public ISerializer CreateSerializer() => inner.CreateSerializer();
        public Node Lower(Node tree) => inner.Lower(tree);
        public Task StampActorAsync(DbConnection connection, DbActorValue actor, CancellationToken ct) => inner.StampActorAsync(connection, actor, ct);
        public ConstraintViolationException? ClassifyConstraintViolation(DbException error) => inner.ClassifyConstraintViolation(error);
    }

    [SkippableFact]
    public async Task Postgres_plannerless_wrapper_real_engine()
    {
        await using var server = PostgresServer.Require();
        var database = await server.CreateDatabaseAsync();
        await using var source = NpgsqlDataSource.Create(database);
        var wrap = new PgWrap(PostgresProvider.Instance);
        Assert.Null(((ISqlProvider)wrap).Planner);
        await MigrationRunner.ApplyAsync(source, PostgresProvider.Instance, new Node[]
        {
            new CreateTable("orders", [new ColumnDef("id", new TypeRef(ColumnType.Uuid), false, true), new ColumnDef("note", new TypeRef(ColumnType.Text)), new ColumnDef("deleted_at", new TypeRef(ColumnType.Timestamp))]),
        });
        await MigrationRunner.ApplyAsync(source, PostgresProvider.Instance, new Node[] { RowHistoryDdl.Install([new RowHistoryTable("orders", "id", "deleted_at", "", [])]) });
        async Task<long> Cnt(string sql) { await using var c = new NpgsqlConnection(database); await c.OpenAsync(); await using var cmd = c.CreateCommand(); cmd.CommandText = sql; return Convert.ToInt64(await cmd.ExecuteScalarAsync()); }
        foreach (Node drop in new Node[] { new DropTrigger("orders", "row_history_u", false), new DropTrigger("zzz", "row_history_d"), new DropFunction("row_history_capture"), new Script([new DropFunction("row_history_capture")]) })
            await Assert.ThrowsAsync<LibraryOwnedObjectException>(() => MigrationRunner.ApplyAsync(source, wrap, new Node[] { drop }));
        Assert.Equal(2L, await Cnt("SELECT count(*) FROM pg_trigger WHERE tgname IN ('row_history_u','row_history_d') AND NOT tgisinternal"));
        Assert.Equal(1L, await Cnt("SELECT count(*) FROM pg_proc WHERE proname = 'row_history_capture'"));
        // A user trigger and function drop through the same plannerless wrapper still works.
        await using (var c = new NpgsqlConnection(database))
        {
            await c.OpenAsync();
            await using var cmd = c.CreateCommand();
            cmd.CommandText = "CREATE FUNCTION fn_u() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN RETURN NULL; END $$; CREATE TRIGGER tr_u AFTER INSERT ON orders FOR EACH ROW EXECUTE FUNCTION fn_u();";
            await cmd.ExecuteNonQueryAsync();
        }
        await MigrationRunner.ApplyAsync(source, wrap, new Node[] { new DropTrigger("orders", "tr_u", false), new DropFunction("fn_u", false) });
        Assert.Equal(0L, await Cnt("SELECT count(*) FROM pg_trigger WHERE tgname = 'tr_u'"));
        Assert.Equal(0L, await Cnt("SELECT count(*) FROM pg_proc WHERE proname = 'fn_u'"));
        // Other case is not owned on PostgreSQL: the server answers, the real objects stay.
        await Assert.ThrowsAnyAsync<Exception>(() => MigrationRunner.ApplyAsync(source, wrap, new Node[] { new DropFunction("ROW_HISTORY_CAPTURE", false) }));
        Assert.Equal(1L, await Cnt("SELECT count(*) FROM pg_proc WHERE proname = 'row_history_capture'"));
    }
}
