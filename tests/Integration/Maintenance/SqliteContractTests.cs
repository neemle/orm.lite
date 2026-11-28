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
    [Fact(DisplayName = "an invalid request is refused before any connection opens: a timeout of zero, MaxFindings 0 or 10 001, a REINDEX naming a table and an index")]
    public async Task Validation_opens_nothing()
    {
        await using var db = await SqliteDatabase.WalAsync();
        var (maintenance, source) = db.With(db.Context.Provider);

        var timeout = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => maintenance.CheckpointAsync(new CheckpointRequest { Timeout = TimeSpan.Zero }));
        var findings = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => maintenance.CheckIntegrityAsync(new IntegrityCheckRequest { MaxFindings = 0 }));
        var above = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => maintenance.CheckIntegrityAsync(new IntegrityCheckRequest { MaxFindings = 10_001 }));
        var both = await Assert.ThrowsAsync<ArgumentException>(() => maintenance.ReindexAsync(new ReindexRequest { Table = Sql.Table("a"), Index = Sql.Index("ix") }));

        Assert.Equal("Timeout", timeout.ParamName);
        Assert.Equal("MaxFindings", findings.ParamName);
        Assert.Equal("MaxFindings", above.ParamName);
        Assert.Equal("request", both.ParamName);
        Assert.Equal(0, source.Opens);
    }

    [Fact(DisplayName = "the results of real commands name their operation, are complete, and ThrowIfNotComplete passes them")]
    public async Task Results()
    {
        await using var db = await SqliteDatabase.WalAsync();

        var checkpoint = await db.Maintenance.CheckpointAsync(new CheckpointRequest { Timeout = TimeSpan.FromSeconds(5) });
        var integrity = await db.Maintenance.CheckIntegrityAsync(new IntegrityCheckRequest { MaxFindings = 10 });

        Assert.Equal(MaintenanceOperation.Checkpoint, checkpoint.Operation);
        Assert.Equal(MaintenanceOperation.IntegrityCheck, integrity.Operation);
        Assert.True(checkpoint.IsComplete);
        Assert.True(integrity.IsComplete);
        checkpoint.ThrowIfNotComplete();
        integrity.ThrowIfNotComplete();
        Assert.Throws<ArgumentNullException>(() => ((IMaintenanceResult)null!).ThrowIfNotComplete());
    }

    [Fact(DisplayName = "the statement activity of a maintenance command carries orm.operation; an ordinary statement's does not")]
    public async Task Activity_tag()
    {
        await using var db = await SqliteDatabase.WalAsync();
        await db.ExecAsync("CREATE TABLE items (id INTEGER PRIMARY KEY, v TEXT)");
        var items = EntityDescriptor.Of("Item", "items", true).Property("Id", "id", ColumnType.Int64, false, true).Property("V", "v", ColumnType.Text, false, false);
        var seen = new List<(string? Statement, object? Operation)>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = s => s.Name == "Neemle.OrmLite",
            Sample = static (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = a => { lock (seen) seen.Add((a.GetTagItem("db.statement") as string, a.GetTagItem("orm.operation"))); },
        };
        ActivitySource.AddActivityListener(listener);

        await db.Maintenance.CheckpointAsync();
        await OrmExec.InsertAsync(db.Context, items, OrmExec.Row(1L, "x"));

        Assert.Contains(seen, s => s.Statement == "PRAGMA wal_checkpoint(TRUNCATE)" && Equals(s.Operation, "Checkpoint"));
        Assert.Contains(seen, s => s.Statement?.StartsWith("INSERT", StringComparison.Ordinal) == true && s.Operation is null);
    }

    [Fact(DisplayName = "on a source outside the library's gated data source the command runs on the real engine with no event")]
    public async Task Ungated_source()
    {
        await using var db = await SqliteDatabase.WalAsync();
        var maintenance = new OrmContext(new RawSource(db.Raw), SqliteProvider.Instance).Maintenance;

        var result = await maintenance.CheckpointAsync();

        Assert.Equal(MaintenanceStatus.Completed, result.Status);
        Assert.Empty(db.Sink.Maintenance);
    }

    private sealed class RawSource(string connectionString) : DbDataSource
    {
        public override string ConnectionString => connectionString;

        protected override DbConnection CreateDbConnection() => new SqliteConnection(connectionString);
    }
}
