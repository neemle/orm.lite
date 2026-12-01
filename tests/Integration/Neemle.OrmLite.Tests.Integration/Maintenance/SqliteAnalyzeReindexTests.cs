using Microsoft.Data.Sqlite;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.Maintenance;

// AC-135-02/04 and AC-136-02/04 on a real SQLite file.
public sealed class SqliteAnalyzeReindexTests
{
    private static async Task SeedAsync(SqliteDatabase db)
    {
        await db.ExecAsync("CREATE TABLE a (id INTEGER PRIMARY KEY, v TEXT)");
        await db.ExecAsync("CREATE UNIQUE INDEX ix_a_v ON a (v)");
        await db.ExecAsync("CREATE TABLE b (id INTEGER PRIMARY KEY, w TEXT)");
        await db.ExecAsync("CREATE INDEX ix_b_w ON b (w)");
        for (var i = 0; i < 20; i++)
        {
            await db.ExecAsync("INSERT INTO a (v) VALUES ('a" + i + "')");
            await db.ExecAsync("INSERT INTO b (w) VALUES ('b" + (i % 3) + "')");
        }
    }

    private static Task<List<string>> StatsAsync(SqliteDatabase db) => db.DumpAsync("SELECT DISTINCT tbl FROM sqlite_stat1 ORDER BY tbl");

    [Fact(DisplayName = "ANALYZE of table a writes statistics for a only; of the whole database for a and b; data is unchanged")]
    public async Task Analyze_scopes()
    {
        await using var db = await SqliteDatabase.WalAsync();
        await SeedAsync(db);
        var before = await db.DumpAsync("SELECT * FROM a UNION ALL SELECT * FROM b");

        await db.Maintenance.AnalyzeAsync(new AnalyzeRequest { Table = Sql.Table("a") });
        var table = await StatsAsync(db);
        await db.Maintenance.AnalyzeAsync();
        var database = await StatsAsync(db);

        Assert.Equal(["a"], table);
        Assert.Equal(["a", "b"], database);
        Assert.Equal(before, await db.DumpAsync("SELECT * FROM a UNION ALL SELECT * FROM b"));
        Assert.Equal(["ANALYZE main.\"a\"", "ANALYZE main"], db.Sink.Maintenance.Select(s => s.Text));
        Assert.All(db.Sink.Maintenance, s => Assert.Equal(MaintenanceOperation.Analyze, s.Operation));
    }

    [Fact(DisplayName = "ANALYZE of a dropped table propagates SQLite's own error")]
    public async Task Analyze_missing_table()
    {
        await using var db = await SqliteDatabase.WalAsync();
        await SeedAsync(db);
        await db.ExecAsync("DROP TABLE b");

        var thrown = await Assert.ThrowsAsync<SqliteException>(() => db.Maintenance.AnalyzeAsync(new AnalyzeRequest { Table = Sql.Table("b") }));

        Assert.Contains("no such table", thrown.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "ANALYZE of a dropped table fails with SQLite's own error when an index of that name exists on another table: no statistics are written and no event is reported")]
    public async Task Analyze_missing_table_with_an_index_of_that_name()
    {
        await using var db = await SqliteDatabase.WalAsync();
        await SeedAsync(db);
        await db.ExecAsync("DROP TABLE a");
        await db.ExecAsync("CREATE INDEX a ON b (w)");

        var thrown = await Assert.ThrowsAsync<SqliteException>(() => db.Maintenance.AnalyzeAsync(new AnalyzeRequest { Table = Sql.Table("a") }));

        Assert.Contains("no such table", thrown.Message, StringComparison.Ordinal);
        Assert.Equal(0, await db.LongAsync("SELECT count(*) FROM sqlite_master WHERE name = 'sqlite_stat1'"));
        Assert.Empty(db.Sink.Maintenance);
    }

    [Fact(DisplayName = "REINDEX of the database, a table and an index keeps the data, the unique index still refuses a duplicate, and the file checks ok")]
    public async Task Reindex_preserves()
    {
        await using var db = await SqliteDatabase.WalAsync();
        await SeedAsync(db);
        var before = await db.DumpAsync("SELECT * FROM a UNION ALL SELECT * FROM b");

        await db.Maintenance.ReindexAsync();
        await db.Maintenance.ReindexAsync(new ReindexRequest { Table = Sql.Table("a") });
        await db.Maintenance.ReindexAsync(new ReindexRequest { Index = Sql.Index("ix_b_w") });

        Assert.Equal(before, await db.DumpAsync("SELECT * FROM a UNION ALL SELECT * FROM b"));
        var duplicate = await Assert.ThrowsAsync<SqliteException>(() => db.ExecAsync("INSERT INTO a (v) VALUES ('a1')"));
        Assert.Equal(19, duplicate.SqliteErrorCode);
        Assert.Equal(["ok"], await db.DumpAsync("PRAGMA integrity_check"));
        Assert.Equal(["REINDEX", "REINDEX main.\"a\"", "REINDEX main.\"ix_b_w\""], db.Sink.Maintenance.Select(s => s.Text));
    }

    [Fact(DisplayName = "REINDEX of a missing index propagates SQLite's own error")]
    public async Task Reindex_missing()
    {
        await using var db = await SqliteDatabase.WalAsync();

        var thrown = await Assert.ThrowsAsync<SqliteException>(() => db.Maintenance.ReindexAsync(new ReindexRequest { Index = Sql.Index("ix_gone") }));

        Assert.Contains("unable to identify the object to be reindexed", thrown.Message, StringComparison.Ordinal);
    }
}
