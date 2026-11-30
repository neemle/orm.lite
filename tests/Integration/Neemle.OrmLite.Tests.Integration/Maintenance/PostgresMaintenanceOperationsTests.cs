using Npgsql;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.Maintenance;

// AC-134-05, AC-135-03/04, AC-136-02/03/04, AC-137-08, AC-138-10 against the throwaway PostgreSQL server.
public sealed class PostgresMaintenanceOperationsTests
{
    private static async Task SeedAsync(PostgresDatabase db)
    {
        await db.ExecAsync("CREATE TABLE a (id int PRIMARY KEY, v text NOT NULL)");
        await db.ExecAsync("CREATE UNIQUE INDEX ix_a_v ON a (v)");
        await db.ExecAsync("CREATE TABLE b (id int PRIMARY KEY, w text NOT NULL)");
        await db.ExecAsync("CREATE INDEX ix_b_w ON b (w)");
        await db.ExecAsync("INSERT INTO a SELECT i, 'a' || i FROM generate_series(1, 200) i");
        await db.ExecAsync("INSERT INTO b SELECT i, 'b' || (i % 7) FROM generate_series(1, 200) i");
    }

    private static Task<long> StatsAsync(PostgresDatabase db, string table) =>
        db.LongAsync("SELECT count(*) FROM pg_stats WHERE schemaname = current_schema() AND tablename = '" + table + "'");

    [PostgresFact(DisplayName = "PostgreSQL VACUUM completes on its own Ops connection outside a transaction, as one Vacuum event; the rows are intact")]
    public async Task Vacuum()
    {
        await using var db = await PostgresDatabase.CreateAsync();
        await SeedAsync(db);
        await db.ExecAsync("DELETE FROM a WHERE id % 2 = 0");
        var before = await db.DumpAsync("SELECT * FROM a ORDER BY id");

        var result = await db.Maintenance.VacuumAsync(new VacuumRequest { Timeout = TimeSpan.FromSeconds(30) });

        Assert.Equal(MaintenanceStatus.Completed, result.Status);
        Assert.Equal(before, await db.DumpAsync("SELECT * FROM a ORDER BY id"));
        var statement = Assert.Single(db.Sink.Maintenance);
        Assert.Equal("VACUUM", statement.Text);
        Assert.Equal(MaintenanceOperation.Vacuum, statement.Operation);
    }

    [PostgresFact(DisplayName = "PostgreSQL ANALYZE of table a fills pg_stats for a only; of the whole database for both; data is unchanged")]
    public async Task Analyze_scopes()
    {
        await using var db = await PostgresDatabase.CreateAsync();
        await SeedAsync(db);
        var before = await db.DumpAsync("SELECT id, v FROM a UNION ALL SELECT id, w FROM b ORDER BY 1, 2");

        await db.Maintenance.AnalyzeAsync(new AnalyzeRequest { Table = Sql.Table("a") });
        var (aAfterTable, bAfterTable) = (await StatsAsync(db, "a"), await StatsAsync(db, "b"));
        await db.Maintenance.AnalyzeAsync();

        Assert.True(aAfterTable > 0);
        Assert.Equal(0, bAfterTable);
        Assert.True(await StatsAsync(db, "b") > 0);
        Assert.Equal(before, await db.DumpAsync("SELECT id, v FROM a UNION ALL SELECT id, w FROM b ORDER BY 1, 2"));
        Assert.Equal(["ANALYZE \"a\"", "ANALYZE"], db.Sink.Maintenance.Select(s => s.Text));
    }

    [PostgresFact(DisplayName = "PostgreSQL ANALYZE of a dropped table propagates 42P01 unchanged")]
    public async Task Analyze_missing()
    {
        await using var db = await PostgresDatabase.CreateAsync();

        var thrown = await Assert.ThrowsAsync<PostgresException>(() => db.Maintenance.AnalyzeAsync(new AnalyzeRequest { Table = Sql.Table("gone") }));

        Assert.Equal("42P01", thrown.SqlState);
    }

    [PostgresFact(DisplayName = "PostgreSQL REINDEX rebuilds exactly the target: an index changes only its relfilenode, a table only its indexes, the database all; data is preserved")]
    public async Task Reindex_targets()
    {
        await using var db = await PostgresDatabase.CreateAsync();
        await SeedAsync(db);
        var before = await db.DumpAsync("SELECT id, v FROM a UNION ALL SELECT id, w FROM b ORDER BY 1, 2");
        string[] indexes = ["a_pkey", "ix_a_v", "b_pkey", "ix_b_w"];
        async Task<long[]> NodesAsync() => await Task.WhenAll(indexes.Select(db.RelFileNodeAsync));

        var start = await NodesAsync();
        await db.Maintenance.ReindexAsync(new ReindexRequest { Index = Sql.Index("ix_a_v") });
        var afterIndex = await NodesAsync();
        await db.Maintenance.ReindexAsync(new ReindexRequest { Table = Sql.Table("b") });
        var afterTable = await NodesAsync();
        await db.Maintenance.ReindexAsync(new ReindexRequest { Timeout = TimeSpan.FromMinutes(2) });
        var afterDatabase = await NodesAsync();

        Assert.Equal([false, true, false, false], start.Zip(afterIndex, (x, y) => x != y));
        Assert.Equal([false, false, true, true], afterIndex.Zip(afterTable, (x, y) => x != y));
        Assert.Equal([true, true, true, true], afterTable.Zip(afterDatabase, (x, y) => x != y));
        Assert.Equal(before, await db.DumpAsync("SELECT id, v FROM a UNION ALL SELECT id, w FROM b ORDER BY 1, 2"));
        var duplicate = await Assert.ThrowsAsync<PostgresException>(() => db.ExecAsync("INSERT INTO a VALUES (999, 'a1')"));
        Assert.Equal("23505", duplicate.SqlState);
        Assert.Equal(["REINDEX INDEX \"ix_a_v\"", "REINDEX TABLE \"b\"", "REINDEX DATABASE"], db.Sink.Maintenance.Select(s => s.Text));
    }

    [PostgresFact(DisplayName = "PostgreSQL REINDEX of a missing index propagates 42P01 unchanged")]
    public async Task Reindex_missing()
    {
        await using var db = await PostgresDatabase.CreateAsync();

        var thrown = await Assert.ThrowsAsync<PostgresException>(() => db.Maintenance.ReindexAsync(new ReindexRequest { Index = Sql.Index("ix_gone") }));

        Assert.Equal("42P01", thrown.SqlState);
    }

    [PostgresFact(DisplayName = "PostgreSQL refuses the checkpoint and the integrity check by capability with no connection opened")]
    public async Task Refused()
    {
        await using var db = await PostgresDatabase.CreateAsync();
        var (maintenance, source) = db.Counting();

        var checkpoint = await Assert.ThrowsAsync<CapabilityNotSupportedException>(() => maintenance.CheckpointAsync());
        var integrity = await Assert.ThrowsAsync<CapabilityNotSupportedException>(() => maintenance.CheckIntegrityAsync());

        Assert.Equal(Capability.Checkpoint, checkpoint.Capability);
        Assert.Equal(Capability.IntegrityCheck, integrity.Capability);
        Assert.Equal("postgres", checkpoint.Provider);
        Assert.Equal(0, source.Opens);
    }
}
