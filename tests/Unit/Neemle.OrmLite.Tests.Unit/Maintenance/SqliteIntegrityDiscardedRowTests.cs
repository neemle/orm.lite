using System.Data;
using Neemle.OrmLite.Sqlite;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Maintenance;

// D15.3 (ORML-298): a foreign-key row past MaxFindings is never read, but its cells are still checked by type, so a
// wrong-typed or missing cell in a discarded row throws exactly as it does in a kept one.
public sealed class SqliteIntegrityDiscardedRowTests
{
    private static readonly Type[] Fk = [typeof(string), typeof(long), typeof(string), typeof(long)];

    private static DataTable Table(Type[] columns, params object?[][] rows)
    {
        var table = new DataTable();
        foreach (var (type, i) in columns.Select((t, i) => (t, i))) table.Columns.Add("c" + i, type).AllowDBNull = true;
        foreach (var row in rows) table.Rows.Add(row.Select(v => v ?? DBNull.Value).ToArray());
        return table;
    }

    private static DataTable Check(string message) => Table([typeof(string)], [message]);

    public static TheoryData<string, DataTableReader, string> Discarded() => new()
    {
        // The one kept finding is the integrity_check message, so every foreign-key row is past MaxFindings.
        { "a number for the table", new([Check("m"), Table([typeof(long), typeof(long), typeof(string), typeof(long)], [1L, 1L, "p", 0L])]), "column 0 is not text." },
        { "text for the rowid", new([Check("m"), Table([typeof(string), typeof(string), typeof(string), typeof(long)], ["t", "1", "p", 0L])]), "column 1 is not an integer." },
        { "a number for the parent", new([Check("m"), Table([typeof(string), typeof(long), typeof(long), typeof(long)], ["t", 1L, 2L, 0L])]), "column 2 is not text." },
        { "text for the key id", new([Check("m"), Table([typeof(string), typeof(long), typeof(string), typeof(string)], ["t", 1L, "p", "0"])]), "column 3 is not an integer." },
        // The first foreign-key row is the kept finding; the second, past MaxFindings, has a missing cell.
        { "no table in the second row", new([Check("ok"), Table(Fk, ["t", 1L, "p", 0L], [null, 2L, "p", 0L])]), "column 0 is not text." },
        { "no parent in the second row", new([Check("ok"), Table(Fk, ["t", 1L, "p", 0L], ["t", 2L, null, 0L])]), "column 2 is not text." },
        { "no key id in the second row", new([Check("ok"), Table(Fk, ["t", 1L, "p", 0L], ["t", 2L, "p", null])]), "column 3 is not an integer." },
    };

    [Theory(DisplayName = "a wrong-typed or missing cell in a foreign-key row past MaxFindings throws MaintenanceUnexpectedResponseException")]
    [MemberData(nameof(Discarded))]
    public async Task Discarded_row_is_checked(string name, DataTableReader reader, string detail)
    {
        var thrown = await Assert.ThrowsAsync<MaintenanceUnexpectedResponseException>(
            () => SqliteProvider.Instance.ReadIntegrityCheckAsync(reader, 1, default).AsTask());

        Assert.Equal(MaintenanceOperation.IntegrityCheck, thrown.Operation);
        Assert.EndsWith(detail, thrown.Message, StringComparison.Ordinal);
        Assert.NotEmpty(name);
    }

    [Fact(DisplayName = "a discarded foreign-key row with no rowid is sound: it is counted and Truncated is set")]
    public async Task Discarded_row_without_rowid()
    {
        var reader = new DataTableReader([Check("ok"), Table(Fk, ["t", 1L, "p", 0L], ["kids", null, "parents", 1L])]);

        var result = await SqliteProvider.Instance.ReadIntegrityCheckAsync(reader, 1, default);

        Assert.Equal(MaintenanceStatus.IssuesFound, result.Status);
        Assert.Equal(["t row 1 references a missing row in p (foreign key 0)"], result.Findings.Select(f => f.Message));
        Assert.True(result.Truncated);
    }
}
