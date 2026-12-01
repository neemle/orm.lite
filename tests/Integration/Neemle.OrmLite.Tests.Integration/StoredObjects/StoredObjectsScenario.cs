using System.Data.Common;
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Integration.StoredObjects;

// ORML-288 on a real engine: the objects are created through the driver, dropped through the typed ops of the runner,
// and read back from the engine's own catalogue. The engine classes pass in only what differs: how to connect, how a
// trigger or a table is counted in the catalogue, how a trigger is made, and which drops row history must refuse.
internal abstract class StoredObjectsScenario(DbDataSource source, ISqlProvider provider, Func<DbConnection> open)
{
    protected abstract Task CreateTriggerAsync(string table, string trigger);

    protected abstract string TriggerCountSql(string trigger);

    protected abstract string TableCountSql(string table);

    // Drops of the objects row history installs for the table 'orders', each of which the library must refuse.
    protected abstract IReadOnlyList<Node> OwnedDrops { get; }

    protected abstract IReadOnlyList<string> OwnedTriggers { get; }

    protected Task ApplyAsync(params Node[] operations) => MigrationRunner.ApplyAsync(source, provider, operations);

    // A statement the library runs for the test (the history triggers need the connection the library opens).
    protected Task RunAsync(string sql) => ApplyAsync(new RawSql(provider.Id, sql));

    protected static CreateTable Table(string name) => new(name,
    [
        new ColumnDef("id", new TypeRef(ColumnType.Uuid), false, true),
        new ColumnDef("note", new TypeRef(ColumnType.Text)),
        new ColumnDef("deleted_at", new TypeRef(ColumnType.Timestamp)),
    ]);

    protected async Task ExecAsync(string sql)
    {
        await using var connection = open();
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    protected async Task<long> CountAsync(string sql)
    {
        await using var connection = open();
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToInt64(await command.ExecuteScalarAsync());
    }

    protected Task<long> TriggersAsync(string trigger) => CountAsync(TriggerCountSql(trigger));

    protected async Task AssertAbsentAsync(string table) => Assert.Equal(0L, await CountAsync(TableCountSql(table)));

    // AC1, AC4: the drop is confirmed in the catalogue, a trigger of another table survives, and ifExists decides what an
    // absent trigger is; a failing drop rolls back the unit it is in.
    public async Task DropTriggerAsync()
    {
        await ApplyAsync(Table("a"), Table("b"));
        await CreateTriggerAsync("a", "tr_a");
        await CreateTriggerAsync("b", "tr_b");
        Assert.Equal(1L, await TriggersAsync("tr_a"));

        await ApplyAsync(new DropTrigger("a", "tr_a"));

        Assert.Equal(0L, await TriggersAsync("tr_a"));
        Assert.Equal(1L, await TriggersAsync("tr_b"));
        await ApplyAsync(new DropTrigger("a", "tr_a"));
        await Assert.ThrowsAnyAsync<Exception>(() => ApplyAsync(Table("late"), new DropTrigger("a", "tr_a", false)));
        await AssertAbsentAsync("late");
        Assert.Equal(1L, await TriggersAsync("tr_b"));
    }

    // AC3: row history is installed and capturing; every refused drop is refused before any statement of its unit, the
    // objects stay, and an update of a tracked row still writes its history row.
    public async Task OwnedObjectsAreRefusedAsync()
    {
        await ApplyAsync(Table("orders"));
        await ApplyAsync(RowHistoryDdl.Install([new RowHistoryTable("orders", "id", "deleted_at", "", [])]));
        await RunAsync($"INSERT INTO orders (id, note) VALUES ('{Guid.NewGuid()}', 'a')");

        foreach (var drop in OwnedDrops)
        {
            var refusal = await Assert.ThrowsAsync<LibraryOwnedObjectException>(() => ApplyAsync(Table("late"), drop));
            Assert.Equal(provider.Id, refusal.Provider);
            await AssertAbsentAsync("late");
        }

        foreach (var trigger in OwnedTriggers) Assert.Equal(1L, await TriggersAsync(trigger));
        await RunAsync("UPDATE orders SET note = 'b'");
        Assert.Equal(1L, await CountAsync("SELECT count(*) FROM row_history"));
    }
}
