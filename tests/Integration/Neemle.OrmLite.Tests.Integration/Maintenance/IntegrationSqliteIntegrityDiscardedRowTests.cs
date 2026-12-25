using Xunit;

namespace Neemle.OrmLite.Tests.Integration.Maintenance;

// D15.3 (ORML-298) on the real engine: a foreign-key row past MaxFindings is never read, but its cells are still checked
// by the storage class of that row, so a wrong-typed or missing cell in a discarded row throws exactly as in a kept one.
public sealed class IntegrationSqliteIntegrityDiscardedRowTests
{
    private static readonly IntegrityCheckRequest One = new() { MaxFindings = 1 };

    public static TheoryData<string, string> Discarded() => new()
    {
        // The first foreign-key row is the kept finding; the second, past MaxFindings, differs from it in one cell.
        { "SELECT 'ok'; SELECT 't', 1, 'p', 0 UNION ALL SELECT 2, 2, 'p', 0;", "column 0 is not text." },
        { "SELECT 'ok'; SELECT 't', 1, 'p', 0 UNION ALL SELECT NULL, 2, 'p', 0;", "column 0 is not text." },
        { "SELECT 'ok'; SELECT 't', 1, 'p', 0 UNION ALL SELECT 't', 'r', 'p', 0;", "column 1 is not an integer." },
        { "SELECT 'ok'; SELECT 't', 1, 'p', 0 UNION ALL SELECT 't', 2, 3, 0;", "column 2 is not text." },
        { "SELECT 'ok'; SELECT 't', 1, 'p', 0 UNION ALL SELECT 't', 2, NULL, 0;", "column 2 is not text." },
        { "SELECT 'ok'; SELECT 't', 1, 'p', 0 UNION ALL SELECT 't', 2, 'p', 'k';", "column 3 is not an integer." },
        { "SELECT 'ok'; SELECT 't', 1, 'p', 0 UNION ALL SELECT 't', 2, 'p', NULL;", "column 3 is not an integer." },
        // The one kept finding is the integrity_check message, so the only foreign-key row is past MaxFindings.
        { "SELECT 'm'; SELECT 1, 2, 'p', 0;", "column 0 is not text." },
    };

    [Theory(DisplayName = "a wrong-typed or missing cell in a foreign-key row past MaxFindings throws MaintenanceUnexpectedResponseException")]
    [MemberData(nameof(Discarded))]
    public async Task Discarded_row_is_checked(string text, string detail)
    {
        await using var db = await SqliteDatabase.WalAsync();
        var (maintenance, _) = db.With(new RenderedBy(text));

        var thrown = await Assert.ThrowsAsync<MaintenanceUnexpectedResponseException>(() => maintenance.CheckIntegrityAsync(One));

        Assert.Equal(MaintenanceOperation.IntegrityCheck, thrown.Operation);
        Assert.EndsWith(detail, thrown.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a discarded foreign-key row with no rowid is sound: it is counted and Truncated is set")]
    public async Task Discarded_row_without_rowid()
    {
        await using var db = await SqliteDatabase.WalAsync();
        var (maintenance, _) = db.With(new RenderedBy("SELECT 'ok'; SELECT 't', 1, 'p', 0 UNION ALL SELECT 'kids', NULL, 'parents', 1;"));

        var result = await maintenance.CheckIntegrityAsync(One);

        Assert.Equal(MaintenanceStatus.IssuesFound, result.Status);
        Assert.Equal(["t row 1 references a missing row in p (foreign key 0)"], result.Findings.Select(f => f.Message));
        Assert.True(result.Truncated);
    }
}
