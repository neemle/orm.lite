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

    [Fact(DisplayName = "ANALYZE of table a writes statistics for a only; of the whole database for a and b; data " +
        "is unchanged")]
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

    [Fact(DisplayName = "ANALYZE of a dropped table fails with no such table")]
    public async Task Analyze_missing_table()
    {
        await using var db = await SqliteDatabase.WalAsync();
        await SeedAsync(db);
        await db.ExecAsync("DROP TABLE b");

        var thrown = await Assert.ThrowsAsync<SqliteException>(() => db.Maintenance.AnalyzeAsync(new AnalyzeRequest { Table = Sql.Table("b") }));

        Assert.Contains("no such table", thrown.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "ANALYZE of a dropped table fails with no such table when an index of that name exists on " +
        "another table: no statistics are written and no event is reported")]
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

    [Fact(DisplayName = "REINDEX of the database, a table and an index keeps the data, the unique index still " +
        "refuses a duplicate, and the file checks ok")]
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

    [Fact(DisplayName = "REINDEX of a dropped table fails with no such table when an index of that name exists on " +
        "another table: nothing is rebuilt, no event is reported")]
    public async Task Reindex_missing_table_with_an_index_of_that_name()
    {
        await using var db = await SqliteDatabase.JournalAsync();
        await SeedAsync(db);
        await db.ExecAsync("DROP TABLE a");
        await db.ExecAsync("CREATE INDEX a ON b (w)");
        var before = db.FileHash();

        var thrown = await Assert.ThrowsAsync<SqliteException>(
            () => db.Maintenance.ReindexAsync(new ReindexRequest { Table = Sql.Table("a") }));

        Assert.Contains("no such table: main.a", thrown.Message, StringComparison.Ordinal);
        Assert.Equal(before, db.FileHash());
        Assert.Empty(db.Sink.All);
    }

    [Fact(DisplayName = "REINDEX of a dropped table with no index of that name fails with no such table, not with " +
        "the unidentified object")]
    public async Task Reindex_missing_table()
    {
        await using var db = await SqliteDatabase.WalAsync();

        var thrown = await Assert.ThrowsAsync<SqliteException>(
            () => db.Maintenance.ReindexAsync(new ReindexRequest { Table = Sql.Table("gone") }));

        Assert.Equal(1, thrown.SqliteErrorCode);
        Assert.Contains("no such table", thrown.Message, StringComparison.Ordinal);
        Assert.Empty(db.Sink.All);
    }

    [Theory(DisplayName = "ANALYZE and REINDEX of a name that only a built-in answers (an eponymous module, the " +
        "catalog) fail with no such table and write nothing")]
    [InlineData("json_each")]
    [InlineData("json_tree")]
    [InlineData("pragma_table_info")]
    [InlineData("sqlite_master")]
    [InlineData("sqlite_schema")]
    public async Task Built_in_names_are_no_table(string name)
    {
        await using var db = await SqliteDatabase.WalAsync();
        await SeedAsync(db);

        var analyze = await Assert.ThrowsAsync<SqliteException>(
            () => db.Maintenance.AnalyzeAsync(new AnalyzeRequest { Table = Sql.Table(name) }));
        var reindex = await Assert.ThrowsAsync<SqliteException>(
            () => db.Maintenance.ReindexAsync(new ReindexRequest { Table = Sql.Table(name) }));

        Assert.Contains("no such table: main." + name, analyze.Message, StringComparison.Ordinal);
        Assert.Contains("no such table: main." + name, reindex.Message, StringComparison.Ordinal);
        Assert.Equal(0, await db.LongAsync("SELECT count(*) FROM sqlite_master WHERE name = 'sqlite_stat1'"));
        Assert.Empty(db.Sink.All);
    }

    [Fact(DisplayName = "ANALYZE and REINDEX of a view over an existing table complete, one event each with the " +
        "unchanged text")]
    public async Task A_view_is_a_table_for_the_guard()
    {
        await using var db = await SqliteDatabase.WalAsync();
        await SeedAsync(db);
        await db.ExecAsync("CREATE VIEW vb AS SELECT * FROM b");

        await db.Maintenance.AnalyzeAsync(new AnalyzeRequest { Table = Sql.Table("vb") });
        await db.Maintenance.ReindexAsync(new ReindexRequest { Table = Sql.Table("vb") });

        Assert.Equal(["ANALYZE main.\"vb\"", "REINDEX main.\"vb\""], db.Sink.Maintenance.Select(s => s.Text));
        Assert.Equal(2, db.Sink.All.Count);
    }

    [Fact(DisplayName = "a table named in another ASCII case is the table, as SQLite resolves it: the statements " +
        "run with the name as given")]
    public async Task The_name_is_case_insensitive()
    {
        await using var db = await SqliteDatabase.WalAsync();
        await SeedAsync(db);

        await db.Maintenance.AnalyzeAsync(new AnalyzeRequest { Table = Sql.Table("A") });
        await db.Maintenance.ReindexAsync(new ReindexRequest { Table = Sql.Table("A") });

        Assert.Equal(["a"], await StatsAsync(db));
        Assert.Equal(["ANALYZE main.\"A\"", "REINDEX main.\"A\""], db.Sink.Maintenance.Select(s => s.Text));
    }

    [Fact(DisplayName = "ANALYZE and REINDEX of a virtual table complete")]
    public async Task A_virtual_table_is_a_table_for_the_guard()
    {
        await using var db = await SqliteDatabase.WalAsync();
        await db.ExecAsync("CREATE VIRTUAL TABLE docs USING fts5(body)");

        await db.Maintenance.AnalyzeAsync(new AnalyzeRequest { Table = Sql.Table("docs") });
        await db.Maintenance.ReindexAsync(new ReindexRequest { Table = Sql.Table("docs") });

        Assert.Equal(["ANALYZE main.\"docs\"", "REINDEX main.\"docs\""], db.Sink.Maintenance.Select(s => s.Text));
    }

    [Fact(DisplayName = "after a guarded call, whether it succeeded or failed, the write lock is free and the " +
        "pooled connection is out of its transaction")]
    public async Task The_guard_leaves_no_transaction_behind()
    {
        await using var db = await SqliteDatabase.WalAsync();
        await SeedAsync(db);

        await db.Maintenance.AnalyzeAsync(new AnalyzeRequest { Table = Sql.Table("a") });
        await db.ExecAsync("INSERT INTO a (v) VALUES ('after-analyze')");
        await db.Maintenance.ReindexAsync(new ReindexRequest { Table = Sql.Table("a") });
        await db.ExecAsync("INSERT INTO a (v) VALUES ('after-reindex')");
        await Assert.ThrowsAsync<SqliteException>(
            () => db.Maintenance.AnalyzeAsync(new AnalyzeRequest { Table = Sql.Table("gone") }));
        await db.ExecAsync("INSERT INTO a (v) VALUES ('after-failure')");
        await db.Maintenance.VacuumAsync();

        Assert.Equal(3L, await db.LongAsync("SELECT count(*) FROM a WHERE v LIKE 'after-%'"));
        Assert.Equal(["ANALYZE main.\"a\"", "REINDEX main.\"a\"", "VACUUM"],
            db.Sink.Maintenance.Select(s => s.Text).Where(t => !t.StartsWith("PRAGMA", StringComparison.Ordinal)));
        Assert.DoesNotContain(db.Sink.All, s => s.Kind != StatementKind.Maintenance);
    }

    // Provenance (ORML-365, FULL, round 1, findings A-F3 and B-6): the name is the table's name exactly, never trimmed.
    [Theory(DisplayName = "a table named with surrounding spaces is another name: the check refuses it as written")]
    [InlineData("a ")]
    [InlineData(" a")]
    public async Task A_padded_name_is_not_the_table(string name)
    {
        await using var db = await SqliteDatabase.WalAsync();
        await SeedAsync(db);

        var thrown = await Assert.ThrowsAsync<SqliteException>(
            () => db.Maintenance.AnalyzeAsync(new AnalyzeRequest { Table = Sql.Table(name) }));

        Assert.Equal("SQLite Error 1: 'no such table: main." + name + "'.", thrown.Message);
        Assert.Empty(db.Sink.Maintenance);
        Assert.Equal(0, await db.LongAsync("SELECT count(*) FROM sqlite_master WHERE name = 'sqlite_stat1'"));
    }
}
