using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Npgsql;

namespace Neemle.OrmLite.Tests.Integration.StoredObjects;

// ORML-288 on a real PostgreSQL: DROP TRIGGER and DROP FUNCTION by name against the server's own catalogue, the
// dependency failure and the overload the empty signature leaves alone, and row history's names refused.
public sealed class PostgresStoredObjectsTests
{
    private sealed class Postgres(NpgsqlDataSource source, string database)
        : StoredObjectsScenario(source, PostgresProvider.Instance, () => new NpgsqlConnection(database))
    {
        protected override IReadOnlyList<Node> OwnedDrops { get; } =
        [
            new DropTrigger("orders", "row_history_u", false),
            new DropTrigger("anything", "row_history_d"),
            new DropFunction("row_history_capture"),
        ];

        protected override IReadOnlyList<string> OwnedTriggers { get; } = ["row_history_u", "row_history_d"];

        protected override Task CreateTriggerAsync(string table, string trigger) =>
            ExecAsync(
                $"CREATE FUNCTION fn_{trigger}() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN RETURN NULL; END $$; "
                + $"CREATE TRIGGER {trigger} AFTER INSERT ON {table} FOR EACH ROW EXECUTE FUNCTION fn_{trigger}();");

        protected override string TriggerCountSql(string trigger) =>
            $"SELECT count(*) FROM pg_trigger WHERE tgname = '{trigger}' AND NOT tgisinternal";

        protected override string TableCountSql(string table) =>
            $"SELECT count(*) FROM information_schema.tables WHERE table_name = '{table}'";

        private Task<long> FunctionsAsync(string function) => CountAsync($"SELECT count(*) FROM pg_proc WHERE proname = '{function}'");

        // AC2: a trigger then its function in one unit; a function a trigger still uses fails with the server's own
        // error and nothing cascades; an overload with arguments stays; ifExists decides an absent function.
        public async Task FunctionsAsync()
        {
            await ApplyAsync(Table("t_fn"));
            await CreateTriggerAsync("t_fn", "trg");

            var dependency = await Assert.ThrowsAsync<PostgresException>(() => ApplyAsync(new DropFunction("fn_trg")));
            Assert.Equal("2BP01", dependency.SqlState);
            Assert.Equal(1L, await FunctionsAsync("fn_trg"));
            Assert.Equal(1L, await TriggersAsync("trg"));

            await ApplyAsync(new DropTrigger("t_fn", "trg"), new DropFunction("fn_trg"));
            Assert.Equal(0L, await FunctionsAsync("fn_trg"));
            Assert.Equal(0L, await TriggersAsync("trg"));

            await ExecAsync("CREATE FUNCTION ov() RETURNS int LANGUAGE sql AS 'SELECT 1'; CREATE FUNCTION ov(i int) RETURNS int LANGUAGE sql AS 'SELECT 1'");
            await ApplyAsync(new DropFunction("ov"));
            Assert.Equal(1L, await FunctionsAsync("ov"));
            Assert.Equal(1L, await CountAsync("SELECT count(*) FROM pg_proc WHERE proname = 'ov' AND pronargs = 1"));

            await ApplyAsync(new DropFunction("absent"));
            var missing = await Assert.ThrowsAsync<PostgresException>(() => ApplyAsync(Table("late"), new DropFunction("absent", false)));
            Assert.Equal("42883", missing.SqlState);
            await AssertAbsentAsync("late");
        }

        // D4: a user trigger that carries a history name on a table history does not track is refused all the same.
        public async Task LookalikeAsync()
        {
            await ApplyAsync(Table("plain"));
            await CreateTriggerAsync("plain", "row_history_u");

            await Assert.ThrowsAsync<LibraryOwnedObjectException>(() => ApplyAsync(new DropTrigger("plain", "row_history_u")));

            Assert.Equal(1L, await TriggersAsync("row_history_u"));
        }
    }

    [SkippableFact(DisplayName = "a trigger is dropped from the catalogue, another table's trigger stays, ifExists makes an absent one a no-op and a failing drop rolls its unit back, on PostgreSQL")]
    public async Task A_trigger_is_dropped()
    {
        await using var server = PostgresServer.Require();
        var database = await server.CreateDatabaseAsync();
        await using var source = NpgsqlDataSource.Create(database);

        await new Postgres(source, database).DropTriggerAsync();
    }

    [SkippableFact(DisplayName = "a function is dropped by name after its trigger, a dependent function fails without cascading, an overload stays and ifExists decides an absent one, on PostgreSQL")]
    public async Task A_function_is_dropped()
    {
        await using var server = PostgresServer.Require();
        var database = await server.CreateDatabaseAsync();
        await using var source = NpgsqlDataSource.Create(database);

        await new Postgres(source, database).FunctionsAsync();
    }

    [SkippableFact(DisplayName = "the history triggers and the capture function are refused before any statement while history keeps capturing, on PostgreSQL")]
    public async Task History_objects_are_refused()
    {
        await using var server = PostgresServer.Require();
        var database = await server.CreateDatabaseAsync();
        await using var source = NpgsqlDataSource.Create(database);

        await new Postgres(source, database).OwnedObjectsAreRefusedAsync();
    }

    [SkippableFact(DisplayName = "a user trigger that carries a history name on an untracked table is refused by name too, on PostgreSQL")]
    public async Task A_lookalike_is_refused_by_name()
    {
        await using var server = PostgresServer.Require();
        var database = await server.CreateDatabaseAsync();
        await using var source = NpgsqlDataSource.Create(database);

        await new Postgres(source, database).LookalikeAsync();
    }
}
