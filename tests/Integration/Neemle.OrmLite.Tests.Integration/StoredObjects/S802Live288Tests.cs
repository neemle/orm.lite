// SCRATCH PROBE of the section 802 lane for ORML-288 (live engines). Never committed to the item chain; pushed only to a probe branch.
using System.Data.Common;
using System.Text;
using Microsoft.Data.Sqlite;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Npgsql;
using Xunit.Abstractions;

namespace Neemle.OrmLite.Tests.Integration.StoredObjects;

internal sealed class LiveWrapPg(string id) : ISqlProvider
{
    private readonly ISqlProvider _inner = PostgresProvider.Instance;
    public string Id => id;
    public CapabilitySet Capabilities => _inner.Capabilities;
    public ISerializer CreateSerializer() => _inner.CreateSerializer();
    public Node Lower(Node tree) => _inner.Lower(tree);
    public Task StampActorAsync(DbConnection connection, DbActorValue actor, CancellationToken ct) => _inner.StampActorAsync(connection, actor, ct);
}

public sealed class S802Live288Tests(ITestOutputHelper output)
{
    private static string U(params int[] cps) => string.Concat(cps.Select(char.ConvertFromUtf32));

    private static List<string> Variants(string owned) =>
    [
        owned.ToUpperInvariant(), owned + " ", " " + owned, owned + "\0", owned + U(0x200b), owned.Replace("o", U(0x43e)), owned.Replace("_", U(0xff3f)),
        owned.Replace("i", U(0x131)), owned.Replace("s", U(0x17f)), "public." + owned, "pg_catalog." + owned, "\"" + owned + "\"", owned + new string('x', 64),
        owned.Replace("history", "histor" + U(0x443)), owned + "\"; DROP TABLE victim; --", "x\"(); DROP TABLE victim; --" + owned, owned + "\ud800",
    ];

    private sealed class Pg(NpgsqlDataSource source, string database, ISqlProvider provider)
        : StoredObjectsScenario(source, provider, () => new NpgsqlConnection(database))
    {
        protected override IReadOnlyList<Node> OwnedDrops { get; } = [];
        protected override IReadOnlyList<string> OwnedTriggers { get; } = [];
        protected override Task CreateTriggerAsync(string table, string trigger) => Task.CompletedTask;
        protected override string TriggerCountSql(string trigger) => $"SELECT count(*) FROM pg_trigger WHERE tgname = '{trigger}' AND NOT tgisinternal";
        protected override string TableCountSql(string table) => $"SELECT count(*) FROM information_schema.tables WHERE table_name = '{table}'";

        public Task Setup() => SetupAsync();

        private async Task SetupAsync()
        {
            await ApplyAsync(Table("orders"), Table("victim"));
            await ApplyAsync(RowHistoryDdl.Install([new RowHistoryTable("orders", "id", "deleted_at", "", [])]));
            await RunAsync($"INSERT INTO orders (id, note) VALUES ('{Guid.NewGuid()}', 'a')");
        }

        public Task<long> Count(string sql) => CountAsync(sql);
        public Task Exec(string sql) => ExecAsync(sql);
        public Task Apply(ISqlProvider p, params Node[] ops) => MigrationRunner.ApplyAsync(Source, p, ops);
        public NpgsqlDataSource Source => source;
        public Task Run(string sql) => RunAsync(sql);
    }

    private string Outcome(Exception? e) => e is null ? "ok" : e is PostgresException pe ? $"PostgresException {pe.SqlState}: {pe.MessageText}" : e.GetType().Name + ": " + e.Message.Split('\n')[0];

    private async Task<string> TryAsync(Func<Task> action)
    {
        try { await action(); return Outcome(null); }
        catch (Exception e) { return Outcome(e); }
    }

    [SkippableFact]
    public async Task PostgresLookalikesAndInjectionLeaveHistoryAlone()
    {
        await using var server = PostgresServer.Require();
        var database = await server.CreateDatabaseAsync();
        await using var source = NpgsqlDataSource.Create(database);
        var pg = new Pg(source, database, PostgresProvider.Instance);
        await pg.Setup();
        Assert.Equal(1L, await pg.Count("SELECT count(*) FROM pg_trigger WHERE tgname = 'row_history_u' AND NOT tgisinternal"));
        Assert.Equal(1L, await pg.Count("SELECT count(*) FROM pg_trigger WHERE tgname = 'row_history_d' AND NOT tgisinternal"));
        Assert.Equal(1L, await pg.Count("SELECT count(*) FROM pg_proc WHERE proname = 'row_history_capture'"));
        var tally = new Dictionary<string, int>();
        var n = 0;
        foreach (var owned in new[] { "row_history_u", "row_history_d" })
            foreach (var v in Variants(owned))
                foreach (var op in new Node[] { new DropTrigger("orders", v), new DropTrigger(v, "x"), new DropFunction(v) })
                {
                    var r = await TryAsync(() => pg.Apply(PostgresProvider.Instance, op));
                    n++;
                    var key = op.GetType().Name + " -> " + r;
                    tally[key] = tally.GetValueOrDefault(key) + 1;
                }
        foreach (var v in Variants("row_history_capture"))
            foreach (var op in new Node[] { new DropFunction(v), new DropTrigger("orders", v) })
            {
                var r = await TryAsync(() => pg.Apply(PostgresProvider.Instance, op));
                n++;
                var key = op.GetType().Name + " -> " + r;
                tally[key] = tally.GetValueOrDefault(key) + 1;
            }
        output.WriteLine($"PG live variants run: {n}");
        foreach (var (k, c) in tally.OrderBy(x => x.Key, StringComparer.Ordinal)) output.WriteLine($"{c,4} x {k}");
        output.WriteLine("triggers u/d: " + await pg.Count("SELECT count(*) FROM pg_trigger WHERE tgname = 'row_history_u' AND NOT tgisinternal") + "/" + await pg.Count("SELECT count(*) FROM pg_trigger WHERE tgname = 'row_history_d' AND NOT tgisinternal"));
        output.WriteLine("capture function: " + await pg.Count("SELECT count(*) FROM pg_proc WHERE proname = 'row_history_capture'"));
        output.WriteLine("victim table: " + await pg.Count("SELECT count(*) FROM information_schema.tables WHERE table_name = 'victim'"));
        var before = await pg.Count("SELECT count(*) FROM row_history");
        await pg.Run("UPDATE orders SET note = 'b'");
        var after = await pg.Count("SELECT count(*) FROM row_history");
        output.WriteLine($"history rows before/after an UPDATE: {before}/{after}");
        Assert.Equal(1L, await pg.Count("SELECT count(*) FROM pg_trigger WHERE tgname = 'row_history_u' AND NOT tgisinternal"));
        Assert.Equal(1L, await pg.Count("SELECT count(*) FROM pg_trigger WHERE tgname = 'row_history_d' AND NOT tgisinternal"));
        Assert.Equal(1L, await pg.Count("SELECT count(*) FROM pg_proc WHERE proname = 'row_history_capture'"));
        Assert.Equal(1L, await pg.Count("SELECT count(*) FROM information_schema.tables WHERE table_name = 'victim'"));
        Assert.True(after > before);
    }

    [SkippableFact]
    public async Task PostgresWrapperWithAnotherIdIsNotRefused()
    {
        await using var server = PostgresServer.Require();
        var database = await server.CreateDatabaseAsync();
        await using var source = NpgsqlDataSource.Create(database);
        var pg = new Pg(source, database, PostgresProvider.Instance);
        await pg.Setup();
        var wrap = new LiveWrapPg("postgres-wrapped");
        output.WriteLine("through the shipped provider: " + await TryAsync(() => pg.Apply(PostgresProvider.Instance, new DropTrigger("orders", "row_history_u", false))));
        output.WriteLine("through a wrapper with the id 'postgres-wrapped', no planner, DropTrigger row_history_u: " + await TryAsync(() => pg.Apply(wrap, new DropTrigger("orders", "row_history_u", false))));
        output.WriteLine("trigger row_history_u count after: " + await pg.Count("SELECT count(*) FROM pg_trigger WHERE tgname = 'row_history_u' AND NOT tgisinternal"));
        output.WriteLine("wrapper DropFunction row_history_capture (triggers still use it): " + await TryAsync(() => pg.Apply(wrap, new DropFunction("row_history_capture", false))));
        output.WriteLine("wrapper DropTrigger row_history_d: " + await TryAsync(() => pg.Apply(wrap, new DropTrigger("orders", "row_history_d", false))));
        output.WriteLine("wrapper DropFunction row_history_capture again: " + await TryAsync(() => pg.Apply(wrap, new DropFunction("row_history_capture", false))));
        output.WriteLine("capture function count after: " + await pg.Count("SELECT count(*) FROM pg_proc WHERE proname = 'row_history_capture'"));
        var before = await pg.Count("SELECT count(*) FROM row_history");
        await pg.Run("UPDATE orders SET note = 'b'");
        output.WriteLine($"history rows before/after an UPDATE: {before}/{await pg.Count("SELECT count(*) FROM row_history")}");
    }

    private sealed class Lite(SqliteFiles files, string name)
        : StoredObjectsScenario(
            SqliteProviderFactory.Instance.CreateDataSource(new OrmLiteOptions { Provider = "sqlite", Path = files.Path(name) }, DbLaneKind.Request),
            SqliteProviderFactory.Instance.CreateProvider(new OrmLiteOptions { Provider = "sqlite", Path = files.Path(name) }),
            () => new SqliteConnection("Data Source=" + files.Path(name) + ";Pooling=False"))
    {
        protected override IReadOnlyList<Node> OwnedDrops { get; } = [];
        protected override IReadOnlyList<string> OwnedTriggers { get; } = [];
        protected override Task CreateTriggerAsync(string table, string trigger) => ExecAsync($"CREATE TRIGGER \"{trigger}\" AFTER INSERT ON \"{table}\" BEGIN SELECT 1; END");
        protected override string TriggerCountSql(string trigger) => $"SELECT count(*) FROM sqlite_schema WHERE type = 'trigger' AND name = '{trigger}'";
        protected override string TableCountSql(string table) => $"SELECT count(*) FROM sqlite_schema WHERE type = 'table' AND name = '{table}'";

        public Task Setup() => SetupAsync();
        private async Task SetupAsync()
        {
            await ApplyAsync(Table("orders"));
            await ApplyAsync(RowHistoryDdl.Install([new RowHistoryTable("orders", "id", "deleted_at", "", [])]));
        }
        public Task Apply(params Node[] ops) => ApplyAsync(ops);
        public Task<long> Count(string sql) => CountAsync(sql);
        public Task Exec(string sql) => ExecAsync(sql);
        public Task Run(string sql) => RunAsync(sql);
        public Task<long> Triggers(string t) => TriggersAsync(t);
        public Task Create(string table, string trigger) => CreateTriggerAsync(table, trigger);
    }

    [Fact]
    public async Task SqliteLookalikesAndNulLeaveHistoryAlone()
    {
        using var files = new SqliteFiles();
        var lite = new Lite(files, "s802a.db");
        await lite.Setup();
        output.WriteLine("history triggers after install: u=" + await lite.Triggers("orm_history_orders_u") + " d=" + await lite.Triggers("orm_history_orders_d"));
        var names = new List<string>
        {
            "orm_hi" + U(0x17f) + "tory_orders_u", "orm_h" + U(0x131) + "story_orders_u", "orm_history_orders_u" + U(0x200b), "orm_history_orders_u\0", "orm_history_orders_u\0x", "main.orm_history_orders_u",
            "orm_history_orders_u ", " orm_history_orders_u", "orm_history_" + U(0xff2f) + "rders_u", "ORM_HISTORY_ORDERS_U".Replace("S", U(0x17f)), "orm_history_orders_u\"; DROP TABLE orders; --",
        };
        foreach (var v in names)
            foreach (var ifExists in new[] { true, false })
                output.WriteLine($"DropTrigger(orders, [{string.Concat(v.Select(c => c < 0x20 || c > 0x7e ? $"\\u{(int)c:x4}" : c.ToString()))}], ifExists={ifExists}) -> " + await TryAsync(() => lite.Apply(new DropTrigger("orders", v, ifExists))));
        output.WriteLine("history triggers after: u=" + await lite.Triggers("orm_history_orders_u") + " d=" + await lite.Triggers("orm_history_orders_d") + " orders table=" + await lite.Count("SELECT count(*) FROM sqlite_schema WHERE type='table' AND name='orders'"));
        Assert.Equal(1L, await lite.Triggers("orm_history_orders_u"));
        Assert.Equal(1L, await lite.Triggers("orm_history_orders_d"));
        Assert.Equal(1L, await lite.Count("SELECT count(*) FROM sqlite_schema WHERE type='table' AND name='orders'"));
    }

    [Fact]
    public async Task SqliteRawRenameThenDropOfTheHistoryNamedTrigger()
    {
        using var files = new SqliteFiles();
        var lite = new Lite(files, "s802b.db");
        await lite.Setup();
        output.WriteLine("rename through a RawSql: " + await TryAsync(() => lite.Run("ALTER TABLE orders RENAME TO orders2")));
        output.WriteLine("history triggers whose tbl_name is orders2 after the rename: " + await lite.Count("SELECT count(*) FROM sqlite_schema WHERE type='trigger' AND tbl_name='orders2' AND name LIKE 'orm_history_orders_%'"));
        output.WriteLine("DropTrigger(orders2, orm_history_orders_u, false): " + await TryAsync(() => lite.Apply(new DropTrigger("orders2", "orm_history_orders_u", false))));
        output.WriteLine("DropTrigger(orders, orm_history_orders_d, false) (the old table name): " + await TryAsync(() => lite.Apply(new DropTrigger("orders", "orm_history_orders_d", false))));
        output.WriteLine("history triggers after: u=" + await lite.Triggers("orm_history_orders_u") + " d=" + await lite.Triggers("orm_history_orders_d"));
    }
}
