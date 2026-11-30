using Microsoft.Data.Sqlite;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.Maintenance;

// AC-137-02/03/09 on a real SQLite file.
public sealed class SqliteCheckpointTests
{
    [Fact(DisplayName = "a WAL file with committed writes checkpoints Completed, leaves a 0-byte -wal file, and a" +
        " fresh connection reads every row")]
    public async Task Completed_and_truncated()
    {
        await using var db = await SqliteDatabase.WalAsync();
        await db.ExecAsync("CREATE TABLE items (id INTEGER PRIMARY KEY, v TEXT)");
        for (var i = 0; i < 50; i++) await db.ExecAsync("INSERT INTO items (v) VALUES ('" + i + "')");
        Assert.True(new FileInfo(db.WalPath).Length > 0);

        var result = await db.Maintenance.CheckpointAsync();

        Assert.Equal(MaintenanceStatus.Completed, result.Status);
        Assert.Equal(0, new FileInfo(db.WalPath).Length);
        Assert.Equal(50, await db.LongAsync("SELECT count(*) FROM items"));
        var statement = Assert.Single(db.Sink.Maintenance);
        Assert.Equal(MaintenanceOperation.Checkpoint, statement.Operation);
        Assert.Equal("PRAGMA wal_checkpoint(TRUNCATE)", statement.Text);
    }

    [Fact(DisplayName = "while another connection holds a read snapshot the checkpoint answers Busy; once the" +
        " reader ends it is Completed")]
    public async Task Busy_then_completed()
    {
        await using var db = await SqliteDatabase.WalAsync(busyTimeoutSeconds: 1);
        await db.ExecAsync("CREATE TABLE items (id INTEGER PRIMARY KEY, v TEXT)");
        await db.ExecAsync("INSERT INTO items (v) VALUES ('a')");
        await using var reader = await db.RawAsync();
        await using var snapshot = reader.BeginTransaction(deferred: true);
        await using (var read = reader.CreateCommand())
        {
            read.Transaction = snapshot;
            read.CommandText = "SELECT count(*) FROM items";
            await read.ExecuteScalarAsync();
        }
        await db.ExecAsync("INSERT INTO items (v) VALUES ('b')");

        var busy = await db.Maintenance.CheckpointAsync();
        await snapshot.CommitAsync();
        var completed = await db.Maintenance.CheckpointAsync();

        Assert.Equal(MaintenanceStatus.Busy, busy.Status);
        Assert.Equal(MaintenanceStatus.Completed, completed.Status);
        Assert.Equal(0, new FileInfo(db.WalPath).Length);
    }

    [Fact(DisplayName = "a rollback-journal file has nothing to write back: Completed, and the file is byte-identical")]
    public async Task Rollback_journal()
    {
        await using var db = await SqliteDatabase.JournalAsync();
        await db.ExecAsync("CREATE TABLE items (id INTEGER PRIMARY KEY)");
        SqliteConnection.ClearAllPools();
        var before = db.FileHash();

        var result = await db.Maintenance.CheckpointAsync();

        Assert.Equal(MaintenanceStatus.Completed, result.Status);
        SqliteConnection.ClearAllPools();
        Assert.Equal(before, db.FileHash());
    }

    public static TheoryData<string, string> Unrecognised() => new()
    {
        { "SELECT 2, 0, 0", "busy=2, log=0, checkpointed=0." },
        { "SELECT 0, 5, 3", "busy=0, log=5, checkpointed=3." },
        { "SELECT 0, 0", "expected 3 columns, got 2." },
        { "SELECT 0, 0, 0 WHERE 0", "expected one row, got none." },
        { "SELECT 0, 0, 0 UNION ALL SELECT 0, 0, 0", "expected one row, got more." },
        { "SELECT 'x', 0, 0", "column 0 is not an integer." },
        { "SELECT 0, NULL, 0", "column 1 is not an integer." },
        { "SELECT 0, 0, 0.5", "column 2 is not an integer." },
        { "SELECT 0, 0, 0; SELECT 1", "expected one result set, got more." },
    };

    [Theory(DisplayName = "an answer of the real engine that the SQLite provider does not recognise throws" +
        " MaintenanceUnexpectedResponseException, and everything is released")]
    [MemberData(nameof(Unrecognised))]
    public async Task Unexpected_answer(string text, string detail)
    {
        await using var db = await SqliteDatabase.WalAsync();
        var (maintenance, _) = db.With(new RenderedBy(text));

        var thrown = await Assert.ThrowsAsync<MaintenanceUnexpectedResponseException>(() =>
            maintenance.CheckpointAsync());

        Assert.Equal(MaintenanceOperation.Checkpoint, thrown.Operation);
        Assert.EndsWith(detail, thrown.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(db.Path, thrown.Message, StringComparison.Ordinal);
        Assert.Equal(MaintenanceStatus.Completed, (await db.Maintenance.CheckpointAsync()).Status);
    }

    [Fact(DisplayName = "ThrowIfNotComplete reports the real Busy checkpoint result and its operation")]
    public async Task Busy_result_guard_reports_the_checkpoint()
    {
        await using var db = await SqliteDatabase.WalAsync(busyTimeoutSeconds: 1);
        await db.ExecAsync("CREATE TABLE items (id INTEGER PRIMARY KEY)");
        await db.ExecAsync("INSERT INTO items VALUES (1)");
        await using var reader = await db.RawAsync();
        await using var snapshot = reader.BeginTransaction(deferred: true);
        await using (var read = reader.CreateCommand())
        {
            read.Transaction = snapshot;
            read.CommandText = "SELECT count(*) FROM items";
            await read.ExecuteScalarAsync();
        }
        await db.ExecAsync("INSERT INTO items VALUES (2)");

        var result = await db.Maintenance.CheckpointAsync();
        var error = Assert.Throws<MaintenanceIncompleteException>(() => result.ThrowIfNotComplete());

        Assert.Equal(MaintenanceStatus.Busy, result.Status);
        Assert.Same(result, error.Result);
        Assert.Equal(MaintenanceOperation.Checkpoint, error.Result.Operation);
        await snapshot.RollbackAsync();
    }
}
