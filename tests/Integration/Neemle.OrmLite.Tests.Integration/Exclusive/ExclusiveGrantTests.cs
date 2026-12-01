using Neemle.OrmLite.Tests.Integration.Maintenance;

namespace Neemle.OrmLite.Tests.Integration.Exclusive;

// AC-141-01 on a real SQLite file in WAL mode: the scope runs the maintenance that cannot run next to other users (a
// checkpoint and VACUUM) on its own connection without deadlocking itself, enters no writer gate, and gives the database
// back intact.
public sealed class ExclusiveGrantTests
{
    private static readonly ExclusiveRequest Request = new() { Timeout = TimeSpan.FromSeconds(10) };

    [Fact(DisplayName = "AC-141-01 an exclusive scope on a WAL file with committed and deleted rows runs a checkpoint and" +
        " VACUUM that complete, and afterwards another flow's write succeeds and the rows are intact")]
    public async Task Scope_runs_checkpoint_and_vacuum()
    {
        await using var db = await Maintenance.SqliteDatabase.WalAsync();
        await db.ExecAsync("CREATE TABLE grant_rows (id INTEGER PRIMARY KEY, label TEXT NOT NULL)");
        for (var id = 1; id <= 200; id++)
            await db.ExecAsync("INSERT INTO grant_rows VALUES (" + id + ", 'row " + id + " with padding to fill pages')");
        await db.ExecAsync("DELETE FROM grant_rows WHERE id % 2 = 0");

        await using (var scope = await db.Maintenance.AcquireExclusiveAsync(Request).Within())
        {
            var checkpoint = await scope.Maintenance.CheckpointAsync().Within();
            var vacuum = await scope.Maintenance.VacuumAsync().Within();

            Assert.Equal(MaintenanceStatus.Completed, checkpoint.Status);
            Assert.Equal(MaintenanceStatus.Completed, vacuum.Status);
        }

        await using (var unit = await UnitOfWork.BeginAsync(db.Context))
        {
            await Waits.ExecAsync(unit.Connection, "INSERT INTO grant_rows VALUES (1000, 'after')", unit.Transaction);
            await unit.CommitAsync();
        }
        Assert.Equal(101, await db.LongAsync("SELECT count(*) FROM grant_rows"));
        Assert.Equal(0, await db.LongAsync("SELECT count(*) FROM grant_rows WHERE id % 2 = 0 AND id < 1000"));
    }

    [Fact(DisplayName = "AC-141-01 the scope and its maintenance enter no writer gate: with the gate held by someone" +
        " else the scope is granted and its checkpoint and VACUUM still complete")]
    public async Task Scope_enters_no_writer_gate()
    {
        await using var db = await Maintenance.SqliteDatabase.WalAsync();
        await db.ExecAsync("CREATE TABLE grant_rows (id INTEGER PRIMARY KEY)");
        await using var writer = await db.Context.Provider.EnterWriteAsync(db.Context.DataSource);
        Assert.NotNull(writer);

        await using var scope = await db.Maintenance.AcquireExclusiveAsync(Request).Within();
        var checkpoint = await scope.Maintenance.CheckpointAsync().Within();
        var vacuum = await scope.Maintenance.VacuumAsync().Within();

        Assert.Equal(MaintenanceStatus.Completed, checkpoint.Status);
        Assert.Equal(MaintenanceStatus.Completed, vacuum.Status);
    }

    [Fact(DisplayName = "AC-141-01 the key the SQLite provider names for a database is the canonical file, so two" +
        " spellings of one file share a gate and a private in-memory database has none")]
    public async Task Database_key()
    {
        await using var db = await Maintenance.SqliteDatabase.WalAsync();
        var spelled = new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder(db.Raw)
            { DataSource = Path.Combine(db.Directory, ".", "maint.db") }.ConnectionString;
        var provider = db.Context.Provider;
        var source = Microsoft.Data.Sqlite.SqliteFactory.Instance.CreateDataSource(db.Raw);
        var respelled = Microsoft.Data.Sqlite.SqliteFactory.Instance.CreateDataSource(spelled);
        var private_memory = Microsoft.Data.Sqlite.SqliteFactory.Instance.CreateDataSource("Data Source=:memory:");

        var key = provider.DatabaseKeyOf(source);

        Assert.NotNull(key);
        Assert.Equal(key, provider.DatabaseKeyOf(respelled));
        Assert.Null(provider.DatabaseKeyOf(private_memory));
    }
}
