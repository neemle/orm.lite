using Microsoft.Data.Sqlite;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.Maintenance;

// AC-134-02/03/04/08 on a real SQLite file.
public sealed class SqliteVacuumTests
{
    private static async Task SeedAsync(SqliteDatabase db)
    {
        await db.ExecAsync("CREATE TABLE items (id INTEGER PRIMARY KEY, v TEXT)");
        await db.ExecAsync("WITH RECURSIVE n(i) AS (SELECT 1 UNION ALL SELECT i + 1 FROM n WHERE i < 2000) INSERT INTO items (v) SELECT printf('%0500d', i) FROM n");
        await db.ExecAsync("DELETE FROM items WHERE id % 2 = 0");
    }

    [Fact(DisplayName = "on a WAL file VACUUM runs after the checkpoint: Completed, freelist 0, the rows intact, two events tagged Vacuum")]
    public async Task Wal_completed()
    {
        await using var db = await SqliteDatabase.WalAsync();
        await SeedAsync(db);
        await db.Maintenance.CheckpointAsync();
        var before = await db.DumpAsync("SELECT id, v FROM items ORDER BY id");

        var result = await db.Maintenance.VacuumAsync();

        Assert.Equal(MaintenanceStatus.Completed, result.Status);
        Assert.Equal(0, await db.LongAsync("PRAGMA freelist_count"));
        Assert.Equal(before, await db.DumpAsync("SELECT id, v FROM items ORDER BY id"));
        var statements = db.Sink.Maintenance.Skip(1).ToList();
        Assert.Equal(["PRAGMA wal_checkpoint(TRUNCATE)", "VACUUM"], statements.Select(s => s.Text));
        Assert.All(statements, s => Assert.Equal(MaintenanceOperation.Vacuum, s.Operation));
    }

    [Fact(DisplayName = "with a reader holding a snapshot the checkpoint answers Busy: the result is Busy, VACUUM is not sent, the pages are unchanged")]
    public async Task Busy_stops_the_pair()
    {
        await using var db = await SqliteDatabase.WalAsync(busyTimeoutSeconds: 1);
        await SeedAsync(db);
        await using var reader = await db.RawAsync();
        await using var snapshot = reader.BeginTransaction(deferred: true);
        await using (var read = reader.CreateCommand())
        {
            read.Transaction = snapshot;
            read.CommandText = "SELECT count(*) FROM items";
            await read.ExecuteScalarAsync();
        }
        var pages = await db.LongAsync("PRAGMA page_count");

        var result = await db.Maintenance.VacuumAsync();

        Assert.Equal(MaintenanceStatus.Busy, result.Status);
        Assert.Equal(["PRAGMA wal_checkpoint(TRUNCATE)"], db.Sink.Maintenance.Select(s => s.Text));
        Assert.Equal(pages, await db.LongAsync("PRAGMA page_count"));
        Assert.Throws<MaintenanceIncompleteException>(() => result.ThrowIfNotComplete());
    }

    [Fact(DisplayName = "on a rollback-journal file VACUUM completes")]
    public async Task Rollback_journal()
    {
        await using var db = await SqliteDatabase.JournalAsync();
        await SeedAsync(db);

        var result = await db.Maintenance.VacuumAsync();

        Assert.Equal(MaintenanceStatus.Completed, result.Status);
        Assert.Equal(0, await db.LongAsync("PRAGMA freelist_count"));
    }

    [Fact(DisplayName = "a VACUUM blocked by a lock a raw connection holds propagates the driver's exception unchanged after the timeout, and releases the gate")]
    public async Task Blocked_propagates()
    {
        await using var db = await SqliteDatabase.JournalAsync(busyTimeoutSeconds: 1);
        await SeedAsync(db);
        await using var holder = await db.RawAsync();
        await using var lock_ = holder.BeginTransaction(deferred: false);

        var thrown = await Assert.ThrowsAsync<SqliteException>(() => db.Maintenance.VacuumAsync(new VacuumRequest { Timeout = TimeSpan.FromSeconds(1) }));

        Assert.Equal(5, thrown.SqliteErrorCode);
        await lock_.RollbackAsync();
        Assert.Equal(MaintenanceStatus.Completed, (await db.Maintenance.VacuumAsync()).Status);
    }

    [Fact(DisplayName = "an unrecognised checkpoint answer inside the pair throws MaintenanceUnexpectedResponseException and VACUUM is not sent")]
    public async Task Unexpected_checkpoint()
    {
        await using var db = await SqliteDatabase.WalAsync();
        var (maintenance, _) = db.With(new RenderedBy("SELECT 0, 2, 1"));

        await Assert.ThrowsAsync<MaintenanceUnexpectedResponseException>(() => maintenance.VacuumAsync());

        Assert.Equal(["SELECT 0, 2, 1"], db.Sink.Maintenance.Select(s => s.Text));
    }
}
