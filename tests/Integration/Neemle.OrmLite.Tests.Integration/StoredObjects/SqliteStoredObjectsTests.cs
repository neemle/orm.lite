using Microsoft.Data.Sqlite;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Integration.StoredObjects;

// ORML-288 on real SQLite: DropTrigger is planned against the catalogue, DropFunction is refused, and row history's own
// triggers are refused by name.
public sealed class SqliteStoredObjectsTests
{
    private sealed class Sqlite(SqliteFiles files, string name)
        : StoredObjectsScenario(
            Source(files, name), Provider(files, name), () => new SqliteConnection("Data Source=" + files.Path(name) + ";Pooling=False"))
    {
        protected override IReadOnlyList<Node> OwnedDrops { get; } =
        [
            new DropTrigger("orders", "orm_history_orders_u", false),
            new DropTrigger("orders", "orm_history_orders_d"),
            new DropTrigger("orders", "ORM_HISTORY_ORDERS_U"),
        ];

        protected override IReadOnlyList<string> OwnedTriggers { get; } = ["orm_history_orders_u", "orm_history_orders_d"];

        protected override Task CreateTriggerAsync(string table, string trigger) =>
            ExecAsync($"CREATE TRIGGER {trigger} AFTER INSERT ON {table} BEGIN SELECT 1; END");

        protected override string TriggerCountSql(string trigger) =>
            $"SELECT count(*) FROM sqlite_schema WHERE type = 'trigger' AND name = '{trigger}'";

        protected override string TableCountSql(string table) =>
            $"SELECT count(*) FROM sqlite_schema WHERE type = 'table' AND name = '{table}'";

        // AC5: a trigger of another table is not the stated table's, so it is neither dropped nor passed silently, and
        // this is what keeps the history trigger of 'orders' out of reach of a drop that states another table.
        public async Task OtherTablesAsync()
        {
            await ApplyAsync(Table("a"), Table("b"));
            await CreateTriggerAsync("b", "tr_b");

            await ApplyAsync(new DropTrigger("a", "tr_b"));
            Assert.Equal(1L, await TriggersAsync("tr_b"));

            await Assert.ThrowsAsync<InvalidOperationException>(() => ApplyAsync(new DropTrigger("a", "TR_B", false)));
            Assert.Equal(1L, await TriggersAsync("tr_b"));

            await ApplyAsync(new DropTrigger("B", "TR_B", false));
            Assert.Equal(0L, await TriggersAsync("tr_b"));
        }

        // AC3 on SQLite: the history trigger of 'orders' is out of reach of a drop that states another table, and a user
        // trigger that only starts with the history prefix is an ordinary trigger.
        public async Task HistoryNamesAsync()
        {
            await ApplyAsync(Table("orders"));
            await ApplyAsync(RowHistoryDdl.Install([new RowHistoryTable("orders", "id", "deleted_at", "", [])]));
            await CreateTriggerAsync("orders", "orm_history_custom");

            await ApplyAsync(new DropTrigger("other", "orm_history_orders_u"));
            await Assert.ThrowsAsync<InvalidOperationException>(() => ApplyAsync(new DropTrigger("other", "orm_history_orders_u", false)));
            Assert.Equal(1L, await TriggersAsync("orm_history_orders_u"));

            await ApplyAsync(new DropTrigger("orders", "orm_history_custom", false));
            Assert.Equal(0L, await TriggersAsync("orm_history_custom"));
            Assert.Equal(1L, await TriggersAsync("orm_history_orders_d"));
        }

        // AC2: DropFunction is refused by capability before any statement of the run's units.
        public async Task FunctionIsRefusedAsync(SqliteFiles files, string name)
        {
            var contribution = MigrationContribution.Of(
                "0001_refused", Reversibility.Irreversible, [Table("late"), new DropFunction("f")]);

            var refusal = await Assert.ThrowsAsync<CapabilityNotSupportedException>(() =>
                MigrationRunner.RunAsync(Source(files, name), Provider(files, name), [contribution]));

            Assert.Equal(Capability.StoredFunction, refusal.Capability);
            await AssertAbsentAsync("late");
            if (await CountAsync("SELECT count(*) FROM sqlite_schema WHERE name = 'schema_migrations'") == 1)
                Assert.Equal(0L, await CountAsync("SELECT count(*) FROM schema_migrations WHERE version = '0001_refused'"));
        }
    }

    private static OrmLiteOptions Options(SqliteFiles files, string name) =>
        new() { Provider = "sqlite", Path = files.Path(name) };

    private static System.Data.Common.DbDataSource Source(SqliteFiles files, string name) =>
        SqliteProviderFactory.Instance.CreateDataSource(Options(files, name), DbLaneKind.Request);

    private static ISqlProvider Provider(SqliteFiles files, string name) =>
        SqliteProviderFactory.Instance.CreateProvider(Options(files, name));

    [Fact(DisplayName = "a trigger is dropped from the catalogue, another table's trigger stays, ifExists makes an absent one a no-op and a failing drop rolls its unit back, on SQLite")]
    public async Task A_trigger_is_dropped()
    {
        using var files = new SqliteFiles();

        await new Sqlite(files, "drop.db").DropTriggerAsync();
    }

    [Fact(DisplayName = "a trigger that sits on another table than the stated one is not dropped, and is not passed over silently without ifExists, on SQLite")]
    public async Task Only_the_stated_tables_trigger_is_dropped()
    {
        using var files = new SqliteFiles();

        await new Sqlite(files, "other.db").OtherTablesAsync();
    }

    [Fact(DisplayName = "the history triggers are refused before any statement while history keeps capturing, and a lookalike trigger or another table's statement reaches nothing, on SQLite")]
    public async Task History_triggers_are_refused()
    {
        using var files = new SqliteFiles();
        await new Sqlite(files, "owned.db").OwnedObjectsAreRefusedAsync();

        await new Sqlite(files, "history.db").HistoryNamesAsync();
    }

    [Fact(DisplayName = "DropFunction is refused by capability and the unit that holds it leaves no table and no history row, on SQLite")]
    public async Task A_function_drop_is_refused()
    {
        using var files = new SqliteFiles();

        await new Sqlite(files, "function.db").FunctionIsRefusedAsync(files, "function.db");
    }
}
