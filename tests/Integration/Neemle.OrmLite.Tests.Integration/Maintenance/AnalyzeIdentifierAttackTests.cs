// Provenance (ORML-155, FULL, round 1): reviewer-authored, placed unchanged except this header and the Skip constant
// with its use, removed with the allow-list line when ORML-367 added the refusal in SqlWriter.Quoted.
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.Maintenance;

public sealed class AnalyzeIdentifierAttackTests
{
    // MAJOR, PRE-EXISTING: malformed UTF-16 names alias a different,
    // valid identifier during the driver's UTF-8 conversion.
    [Theory]
    [InlineData(0xD800)]
    [InlineData(0xDC00)]
    public async Task Unpaired_surrogate_must_not_analyze_replacement_name(
        int surrogate)
    {
        await using var db = await SqliteDatabase.WalAsync();
        await db.ExecAsync("""
            CREATE TABLE "victim�"(w INTEGER);
            CREATE INDEX ix_replacement ON "victim�"(w);
            INSERT INTO "victim�" VALUES (1), (2);
            ANALYZE main;
            DELETE FROM sqlite_stat1;
            """);

        var requested = "victim" + (char)surrogate;
        Assert.NotEqual("victim\uFFFD", requested);

        var error = await Record.ExceptionAsync(() =>
            db.Maintenance.AnalyzeAsync(
                new AnalyzeRequest { Table = Sql.Table(requested) }));

        // HEAD fails here: victim�|ix_replacement|2 1.
        Assert.Empty(await db.DumpAsync("""
            SELECT tbl, idx, stat FROM sqlite_stat1
            WHERE idx = 'ix_replacement'
            """));

        Assert.NotNull(error);
        Assert.Empty(db.Sink.Maintenance);
    }
}
