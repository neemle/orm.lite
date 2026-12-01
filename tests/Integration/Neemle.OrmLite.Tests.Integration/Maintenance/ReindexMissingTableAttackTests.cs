// Provenance (ORML-155, FULL, round 2): reviewer-authored, placed unchanged except this header and the Skip constant with
// its use. The test is HELD (section 803.8) and allow-listed in tests/integration-allowlist.txt: the table-scope REINDEX has no
// probe and the parent had none; ORML-155 scopes the probe to AnalyzeAsync, ORML-364 owes the REINDEX.
using Microsoft.Data.Sqlite;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.Maintenance;

public sealed class ReindexMissingTableAttackTests
{
    private const string Held = "HELD (section 803.8): ORML-364 owes a table-scope REINDEX that cannot rebuild another "
        + "table's same-named index (ORML-155 FULL round 2, finding N2).";

    // MAJOR; PRE-EXISTING, verified against HEAD^:
    // ReindexAsync and its ambiguous SQLite rendering already existed.
    //
    // Exact input: drop table a, create index a on b(w), then request
    // ReindexAsync(Table = a). HEAD successfully rebuilds b's index.
    //
    // This is a separate operation from the held ANALYZE findings.
    //
    // Smallest fix for this ordinary-table case: execute the table probe
    // before table-scoped REINDEX under the same gate and connection.
    [Fact(Skip = Held)]
    public async Task Missing_table_must_not_reindex_another_tables_index()
    {
        await using var db = await SqliteDatabase.WalAsync();
        await db.ExecAsync("""
            CREATE TABLE a(v INTEGER);
            CREATE TABLE b(w INTEGER);
            INSERT INTO b VALUES (1), (2);
            DROP TABLE a;
            CREATE INDEX a ON b(w);
            """);

        Assert.Equal(0L, await db.LongAsync("""
            SELECT count(*) FROM sqlite_schema
            WHERE type = 'table' AND name = 'a'
            """));
        Assert.Equal(1L, await db.LongAsync("""
            SELECT count(*) FROM sqlite_schema
            WHERE type = 'index' AND name = 'a' AND tbl_name = 'b'
            """));

        // HEAD fails: no exception is thrown.
        await Assert.ThrowsAsync<SqliteException>(() =>
            db.Maintenance.ReindexAsync(
                new ReindexRequest { Table = Sql.Table("a") }));
    }
}
