// Provenance (ORML-155, FULL, round 1): reviewer-authored, placed unchanged except this header and the Skip constant with
// its use. Both cases are HELD (section 803.8) and allow-listed in tests/integration-allowlist.txt: SqlWriter.Quoted does not
// refuse an unpaired surrogate, a defect of the parent too; ORML-367 owes the refusal.
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.Maintenance;

public sealed class AnalyzeIdentifierAttackTests
{
    private const string Held = "HELD (section 803.8): ORML-367 owes a refusal of a name with an unpaired surrogate "
        + "(ORML-155 FULL round 1, finding S1).";

    // MAJOR, PRE-EXISTING: malformed UTF-16 names alias a different,
    // valid identifier during the driver's UTF-8 conversion.
    [Theory(Skip = Held)]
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
