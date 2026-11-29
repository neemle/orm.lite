using Microsoft.Data.Sqlite;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.Maintenance;

// AC-138-02..08 on real SQLite databases.
public sealed class SqliteIntegrityTests
{
    private static async Task OrphansAsync(SqliteDatabase db, int count)
    {
        await using var raw = await db.RawAsync();
        await Sql.ExecAsync(raw, "CREATE TABLE parent (id INTEGER PRIMARY KEY)");
        await Sql.ExecAsync(raw, "CREATE TABLE child (id INTEGER PRIMARY KEY, parent_id INTEGER REFERENCES parent (id))");
        await Sql.ExecAsync(raw, "PRAGMA foreign_keys=OFF");
        for (var i = 1; i <= count; i++) await Sql.ExecAsync(raw, "INSERT INTO child (id, parent_id) VALUES (" + i + ", " + (900 + i) + ")");
    }

    [Fact(DisplayName = "a healthy file is Completed with no findings, as one IntegrityCheck event")]
    public async Task Healthy_file()
    {
        await using var db = await SqliteDatabase.WalAsync();
        await db.ExecAsync("CREATE TABLE t (id INTEGER PRIMARY KEY, v TEXT)");

        var result = await db.Maintenance.CheckIntegrityAsync();

        Assert.Equal(MaintenanceStatus.Completed, result.Status);
        Assert.Empty(result.Findings);
        Assert.False(result.Truncated);
        var statement = Assert.Single(db.Sink.Maintenance);
        Assert.Equal(MaintenanceOperation.IntegrityCheck, statement.Operation);
    }

    [Fact(DisplayName = "an in-memory database is Completed")]
    public async Task In_memory()
    {
        await using var db = await SqliteDatabase.MemoryAsync();

        Assert.Equal(MaintenanceStatus.Completed, (await db.Maintenance.CheckIntegrityAsync()).Status);
    }

    [Fact(DisplayName = "two orphan rows are IssuesFound with one sentence each naming the child, the rowid, the parent and the key")]
    public async Task Foreign_key_violations()
    {
        await using var db = await SqliteDatabase.WalAsync();
        await OrphansAsync(db, 2);

        var result = await db.Maintenance.CheckIntegrityAsync();

        Assert.Equal(MaintenanceStatus.IssuesFound, result.Status);
        Assert.Equal(
            ["child row 1 references a missing row in parent (foreign key 0)", "child row 2 references a missing row in parent (foreign key 0)"],
            result.Findings.Select(f => f.Message));
    }

    [Fact(DisplayName = "an index made inconsistent is IssuesFound with SQLite's text, and the file is byte-identical afterwards")]
    public async Task Structural_corruption()
    {
        await using var db = await SqliteDatabase.JournalAsync();
        await using (var raw = await db.RawAsync())
        {
            await Sql.ExecAsync(raw, "CREATE TABLE t (a INTEGER, b INTEGER)");
            await Sql.ExecAsync(raw, "CREATE INDEX ix_t ON t (a)");
            for (var i = 1; i <= 5; i++) await Sql.ExecAsync(raw, "INSERT INTO t (a, b) VALUES (" + i + ", " + (1000 - i) + ")");
            await Sql.ExecAsync(raw, "PRAGMA writable_schema=ON");
            await Sql.ExecAsync(raw, "UPDATE sqlite_schema SET sql = 'CREATE INDEX ix_t ON t (b)' WHERE name = 'ix_t'");
            await Sql.ExecAsync(raw, "PRAGMA writable_schema=OFF");
        }
        SqliteConnection.ClearAllPools();
        var expected = await db.DumpAsync("PRAGMA integrity_check");
        SqliteConnection.ClearAllPools();
        var before = db.FileHash();

        var result = await db.Maintenance.CheckIntegrityAsync();

        Assert.Equal(MaintenanceStatus.IssuesFound, result.Status);
        Assert.NotEqual(["ok"], expected);
        Assert.Equal(expected, result.Findings.Select(f => f.Message));
        SqliteConnection.ClearAllPools();
        Assert.Equal(before, db.FileHash());
    }

    [Theory(DisplayName = "five findings with MaxFindings 3 keep 3 and are Truncated; with MaxFindings 5 keep all 5")]
    [InlineData(3, 3, true)]
    [InlineData(5, 5, false)]
    public async Task Bounded(int max, int kept, bool truncated)
    {
        await using var db = await SqliteDatabase.WalAsync();
        await OrphansAsync(db, 5);

        var result = await db.Maintenance.CheckIntegrityAsync(new IntegrityCheckRequest { MaxFindings = max });

        Assert.Equal(kept, result.Findings.Count);
        Assert.Equal(truncated, result.Truncated);
    }

    [Fact(DisplayName = "a file that is not a database propagates SQLite's NOTADB error, and the connection is released")]
    public async Task Not_a_database()
    {
        await using var db = await SqliteDatabase.JournalAsync();
        SqliteConnection.ClearAllPools();
        var sound = await File.ReadAllBytesAsync(db.Path);
        await File.WriteAllTextAsync(db.Path, new string('x', 8192));

        var thrown = await Assert.ThrowsAsync<SqliteException>(() => db.Maintenance.CheckIntegrityAsync());

        Assert.Equal(26, thrown.SqliteErrorCode);
        SqliteConnection.ClearAllPools();
        await File.WriteAllBytesAsync(db.Path, sound);
        Assert.Equal(MaintenanceStatus.Completed, (await db.Maintenance.CheckIntegrityAsync()).Status);
    }

    [Fact(DisplayName = "the integrity check takes no gate: inside an open unit of work on the same database it returns without waiting")]
    public async Task No_gate()
    {
        await using var db = await SqliteDatabase.WalAsync();
        await using var unit = await UnitOfWork.BeginAsync(db.Context);

        var result = await db.Maintenance.CheckIntegrityAsync().WaitAsync(TimeSpan.FromSeconds(1));

        Assert.Equal(MaintenanceStatus.Completed, result.Status);
        await unit.CommitAsync();
    }

    public static TheoryData<string, string> Unrecognised() => new()
    {
        { "SELECT 'ok', 'x'; SELECT 1, 2, 3, 4 WHERE 0;", "integrity_check: expected 1 column, got 2." },
        { "SELECT 'ok' WHERE 0; SELECT 1, 2, 3, 4 WHERE 0;", "integrity_check: expected rows, got none." },
        { "SELECT 'ok' UNION ALL SELECT 'bad'; SELECT 1, 2, 3, 4 WHERE 0;", "integrity_check: ok mixed with messages." },
        { "SELECT 1; SELECT 1, 2, 3, 4 WHERE 0;", "column 0 is not text." },
        { "SELECT 'ok';", "foreign_key_check: the result set is missing." },
        { "SELECT 'ok'; SELECT 1, 2, 3 WHERE 0;", "foreign_key_check: expected 4 columns, got 3." },
        { "SELECT 'ok'; SELECT 1, 2, 'p', 0;", "column 0 is not text." },
        { "SELECT 'ok'; SELECT 't', 'r', 'p', 0;", "column 1 is not an integer." },
        { "SELECT 'ok'; SELECT 't', 2, NULL, 0;", "column 2 is not text." },
        { "SELECT 'ok'; SELECT 't', 2, 'p', 'k';", "column 3 is not an integer." },
        { "SELECT 'ok'; SELECT 't', 2, 'p', 0 WHERE 0; SELECT 'ok';", "expected two result sets, got more." },
    };

    [Theory(DisplayName = "an answer of the real engine that the SQLite provider does not recognise throws MaintenanceUnexpectedResponseException")]
    [MemberData(nameof(Unrecognised))]
    public async Task Unexpected_answer(string text, string detail)
    {
        await using var db = await SqliteDatabase.WalAsync();
        var (maintenance, _) = db.With(new RenderedBy(text));

        var thrown = await Assert.ThrowsAsync<MaintenanceUnexpectedResponseException>(() => maintenance.CheckIntegrityAsync());

        Assert.Equal(MaintenanceOperation.IntegrityCheck, thrown.Operation);
        Assert.EndsWith(detail, thrown.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a sound answer with a WITHOUT-ROWID-shaped foreign-key row (null rowid) is read as a sentence without a rowid")]
    public async Task Null_rowid()
    {
        await using var db = await SqliteDatabase.WalAsync();
        var (maintenance, _) = db.With(new RenderedBy("SELECT 'ok'; SELECT 'kids', NULL, 'parents', 1;"));

        var result = await maintenance.CheckIntegrityAsync();

        Assert.Equal(["kids references a missing row in parents (foreign key 1)"], result.Findings.Select(f => f.Message));
    }
}
