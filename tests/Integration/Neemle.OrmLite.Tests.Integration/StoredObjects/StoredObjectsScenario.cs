using System.Data.Common;
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Integration.StoredObjects;

// ORML-288 on a real engine: the objects are created through the driver, dropped through the typed ops of the runner,
// and read back from the engine's own catalogue. The engine classes pass in only what differs: how to connect, how a
// trigger or a table is counted in the catalogue and how a trigger is made.
internal abstract class StoredObjectsScenario(DbDataSource source, ISqlProvider provider, Func<DbConnection> open)
{
    protected abstract Task CreateTriggerAsync(string table, string trigger);

    protected abstract string TriggerCountSql(string trigger);

    protected abstract string TableCountSql(string table);

    protected Task ApplyAsync(params Node[] operations) => MigrationRunner.ApplyAsync(source, provider, operations);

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
}
