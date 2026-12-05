// Provenance (ORML-155, FULL, round 2): reviewer-authored, placed unchanged except this header and the removal of
// the Skip constant with its use. The test was HELD (section 803.8) until ORML-364 delivered the table-scope REINDEX
// guard.
using Microsoft.Data.Sqlite;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.Maintenance;

public sealed class ReindexMissingTableAttackTests
{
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
    [Fact]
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
