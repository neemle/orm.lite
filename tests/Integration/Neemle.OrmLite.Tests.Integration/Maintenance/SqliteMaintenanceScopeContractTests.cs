using Neemle.OrmLite.Tests.Integration.Exclusive;

namespace Neemle.OrmLite.Tests.Integration.Maintenance;

// The serial-await contract of an exclusive scope (ORML-305, ADR 5c873445): a scope's calls are awaited one after the
// other and before the scope is disposed. VACUUM, ANALYZE and REINDEX leave the calling context before they read the
// scope's connection, so a call that is not awaited before disposal is outside the contract and is not asserted here.
public sealed class SqliteMaintenanceScopeContractTests
{
    [Fact]
    public async Task Calls_awaited_in_turn_then_disposal_leave_the_file_usable_and_the_scope_refused()
    {
        await using var db = await SqliteDatabase.JournalAsync().Within();
        await db.ExecAsync("CREATE TABLE items (id INTEGER PRIMARY KEY, value TEXT)").Within();
        await db.ExecAsync("CREATE INDEX ix_items_value ON items (value)").Within();
        await db.ExecAsync("INSERT INTO items VALUES (1, 'kept')").Within();

        var request = new ExclusiveRequest { Timeout = Waits.Bound };
        var scope = await db.Maintenance.AcquireExclusiveAsync(request).Within();
        var maintenance = scope.Maintenance;

        Assert.Equal(MaintenanceStatus.Completed, (await maintenance.VacuumAsync().Within()).Status);
        await maintenance.AnalyzeAsync(new AnalyzeRequest { Table = Sql.Table("items") }).Within();
        await maintenance.ReindexAsync(new ReindexRequest { Index = Sql.Index("ix_items_value") }).Within();
        await scope.DisposeAsync().AsTask().Within();

        Assert.Throws<ObjectDisposedException>(() => scope.Maintenance);
        Assert.Equal(1L, await db.LongAsync("SELECT count(*) FROM items WHERE value = 'kept'").Within());
        await using var next = await db.Maintenance.AcquireExclusiveAsync(request).Within();
    }
}
