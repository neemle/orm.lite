using System.Data.Common;
using System.Diagnostics;
using Microsoft.Data.Sqlite;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Sqlite;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.Maintenance;

// D15.1/D15.2 on a real SQLite file: validation before any connection, the results' contract, diagnostics.
public sealed class SqliteContractTests
{
    [Fact(DisplayName = "an invalid request is refused before any connection opens: a timeout of zero")]
    public async Task Validation_opens_nothing()
    {
        await using var db = await SqliteDatabase.WalAsync();
        var (maintenance, source) = db.With(db.Context.Provider);

        var timeout = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            maintenance.CheckpointAsync(new CheckpointRequest { Timeout = TimeSpan.Zero }));

        Assert.Equal("Timeout", timeout.ParamName);
        Assert.Equal(0, source.Opens);
    }

    [Fact(DisplayName = "the checkpoint result names its operation, is complete and passes ThrowIfNotComplete")]
    public async Task Results()
    {
        await using var db = await SqliteDatabase.WalAsync();

        var checkpoint = await db.Maintenance.CheckpointAsync(
            new CheckpointRequest { Timeout = TimeSpan.FromSeconds(5) });

        Assert.Equal(MaintenanceOperation.Checkpoint, checkpoint.Operation);
        Assert.True(checkpoint.IsComplete);
        checkpoint.ThrowIfNotComplete();
        Assert.Throws<ArgumentNullException>(() => ((IMaintenanceResult)null!).ThrowIfNotComplete());
    }

    [Fact(DisplayName = "the statement activity of a maintenance command carries orm.operation; an ordinary" +
        " statement's does not")]
    public async Task Activity_tag()
    {
        await using var db = await SqliteDatabase.WalAsync();
        await db.ExecAsync("CREATE TABLE items (id INTEGER PRIMARY KEY, v TEXT)");
        var items = EntityDescriptor.Of("Item", "items", true).Property("Id", "id", ColumnType.Int64, false, true)
            .Property("V", "v", ColumnType.Text, false, false);
        var seen = new List<(string? Statement, object? Operation)>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = s => s.Name == "Neemle.OrmLite",
            Sample = static (ref ActivityCreationOptions<ActivityContext> _) =>
                ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = a =>
            {
                lock (seen) seen.Add((a.GetTagItem("db.statement") as string, a.GetTagItem("orm.operation")));
            },
        };
        ActivitySource.AddActivityListener(listener);

        await db.Maintenance.CheckpointAsync();
        await OrmExec.InsertAsync(db.Context, items, OrmExec.Row(1L, "x"));

        Assert.Contains(seen, s => s.Statement == "PRAGMA wal_checkpoint(TRUNCATE)"
            && Equals(s.Operation, "Checkpoint"));
        Assert.Contains(seen, s => s.Statement?.StartsWith("INSERT", StringComparison.Ordinal) == true
            && s.Operation is null);
    }

    [Fact(DisplayName = "on a source outside the library's gated data source the command runs on the real engine" +
        " with no event")]
    public async Task Ungated_source()
    {
        await using var db = await SqliteDatabase.WalAsync();
        var maintenance = new OrmContext(new RawSource(db.Raw), SqliteProvider.Instance).Maintenance;

        var result = await maintenance.CheckpointAsync();

        Assert.Equal(MaintenanceStatus.Completed, result.Status);
        Assert.Empty(db.Sink.Maintenance);
    }

    [Fact(DisplayName = "ordinary gated scalar and reader commands return SQLite data without a maintenance tag")]
    public async Task Ordinary_reads_are_not_maintenance()
    {
        const string countSql = "SELECT COUNT(*) FROM checkpoint_ordinary_reads";
        const string rowsSql = "SELECT id FROM checkpoint_ordinary_reads ORDER BY id";
        await using var db = await SqliteDatabase.WalAsync();
        await db.ExecAsync("CREATE TABLE checkpoint_ordinary_reads (id INTEGER PRIMARY KEY)");
        await db.ExecAsync("INSERT INTO checkpoint_ordinary_reads VALUES (4), (7)");
        var seen = new System.Collections.Concurrent.ConcurrentQueue<Activity>();
        using var listener = Listen(seen);

        await using var count = db.Context.DataSource.CreateCommand(countSql);
        Assert.Equal(2L, await count.ExecuteScalarAsync());
        await using var rows = db.Context.DataSource.CreateCommand(rowsSql);
        await using var reader = await rows.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        Assert.Equal(4L, reader.GetInt64(0));
        Assert.True(await reader.ReadAsync());
        Assert.Equal(7L, reader.GetInt64(0));
        Assert.False(await reader.ReadAsync());

        foreach (var sql in new[] { countSql, rowsSql })
        {
            var activity = Assert.Single(seen, item => Equals(item.GetTagItem("db.statement"), sql));
            Assert.Null(activity.GetTagItem("orm.operation"));
        }
    }

    private static ActivityListener Listen(System.Collections.Concurrent.ConcurrentQueue<Activity> seen)
    {
        var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == "Neemle.OrmLite",
            Sample = static (ref ActivityCreationOptions<ActivityContext> _) =>
                ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activity => seen.Enqueue(activity),
        };
        ActivitySource.AddActivityListener(listener);
        return listener;
    }

    private sealed class RawSource(string connectionString) : DbDataSource
    {
        public override string ConnectionString => connectionString;

        protected override DbConnection CreateDbConnection() => new SqliteConnection(connectionString);
    }
}
