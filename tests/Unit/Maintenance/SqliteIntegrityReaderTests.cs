using System.Data;
using Neemle.OrmLite.Sqlite;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Maintenance;

// D15.3: SQLite reads integrity_check's set and foreign_key_check's set; the first N findings are kept.
public sealed class SqliteIntegrityReaderTests
{
    private static IMaintenanceProvider Sqlite => SqliteProvider.Instance;

    private static readonly Type[] Fk = [typeof(string), typeof(long), typeof(string), typeof(long)];

    private static DataTable Table(Type[] columns, params object?[][] rows)
    {
        var table = new DataTable();
        foreach (var (type, i) in columns.Select((t, i) => (t, i))) table.Columns.Add("c" + i, type).AllowDBNull = true;
        foreach (var row in rows) table.Rows.Add(row.Select(v => v ?? DBNull.Value).ToArray());
        return table;
    }

    private static DataTable Check(params string[] messages) => Table([typeof(string)], messages.Select(m => new object?[] { m }).ToArray());

    private static DataTable Keys(params object?[][] rows) => Table(Fk, rows);

    private static DataTableReader Answer(params DataTable[] sets) => new(sets);

    private static Task<IntegrityCheckResult> Read(DataTableReader reader, int max = 100) =>
        Sqlite.ReadIntegrityCheckAsync(reader, max, default).AsTask();

    [Fact(DisplayName = "ok and no foreign-key rows is Completed with no findings")]
    public async Task Sound()
    {
        var result = await Read(Answer(Check("ok"), Keys()));

        Assert.Equal(MaintenanceStatus.Completed, result.Status);
        Assert.Empty(result.Findings);
        Assert.False(result.Truncated);
    }

    [Fact(DisplayName = "integrity_check messages are findings, verbatim")]
    public async Task Messages()
    {
        var result = await Read(Answer(Check("row 3 missing from index ix_a", "wrong # of entries in index ix_a"), Keys()));

        Assert.Equal(MaintenanceStatus.IssuesFound, result.Status);
        Assert.Equal(["row 3 missing from index ix_a", "wrong # of entries in index ix_a"], result.Findings.Select(f => f.Message));
        Assert.False(result.Truncated);
    }

    [Fact(DisplayName = "a foreign-key row is rendered as one sentence; a WITHOUT ROWID row names no rowid")]
    public async Task Foreign_keys()
    {
        var result = await Read(Answer(Check("ok"), Keys(["child", 7L, "parent", 0L], ["kids", null, "parents", 1L])));

        Assert.Equal(MaintenanceStatus.IssuesFound, result.Status);
        Assert.Equal(
            ["child row 7 references a missing row in parent (foreign key 0)", "kids references a missing row in parents (foreign key 1)"],
            result.Findings.Select(f => f.Message));
    }

    [Theory(DisplayName = "the first MaxFindings findings are kept across both sets, and Truncated tells there were more")]
    [InlineData(3, 3, true)]
    [InlineData(4, 4, true)]
    [InlineData(5, 5, false)]
    [InlineData(6, 5, false)]
    public async Task Bounded(int max, int kept, bool truncated)
    {
        var result = await Read(Answer(Check("a", "b", "c"), Keys(["t", 1L, "p", 0L], ["t", 2L, "p", 0L])), max);

        Assert.Equal(kept, result.Findings.Count);
        Assert.Equal(truncated, result.Truncated);
        string[] all = ["a", "b", "c", "t row 1 references a missing row in p (foreign key 0)", "t row 2 references a missing row in p (foreign key 0)"];
        Assert.Equal(all[..kept],
            result.Findings.Select(f => f.Message));
    }

    public static TheoryData<string, DataTableReader, string> Unexpected() => new()
    {
        { "two columns in the check", Answer(Table([typeof(string), typeof(string)], ["ok", "x"]), Keys()), "integrity_check: expected 1 column, got 2." },
        { "no rows in the check", Answer(Check(), Keys()), "integrity_check: expected rows, got none." },
        { "ok mixed with a message", Answer(Check("ok", "bad"), Keys()), "integrity_check: ok mixed with messages." },
        { "a message mixed with ok", Answer(Check("bad", "ok"), Keys()), "integrity_check: ok mixed with messages." },
        { "a number in the check", Answer(Table([typeof(long)], [1L]), Keys()), "column 0 is not text." },
        { "the foreign-key set missing", Answer(Check("ok")), "foreign_key_check: the result set is missing." },
        { "three columns in the foreign-key set", Answer(Check("ok"), Table([typeof(string), typeof(long), typeof(string)])), "foreign_key_check: expected 4 columns, got 3." },
        { "a number for the table", Answer(Check("ok"), Table([typeof(long), typeof(long), typeof(string), typeof(long)], [1L, 1L, "p", 0L])), "column 0 is not text." },
        { "text for the rowid", Answer(Check("ok"), Table([typeof(string), typeof(string), typeof(string), typeof(long)], ["t", "1", "p", 0L])), "column 1 is not an integer." },
        { "no parent", Answer(Check("ok"), Keys(["t", 1L, null, 0L])), "column 2 is not text." },
        { "text for the key id", Answer(Check("ok"), Table([typeof(string), typeof(long), typeof(string), typeof(string)], ["t", 1L, "p", "0"])), "column 3 is not an integer." },
        { "a third set", Answer(Check("ok"), Keys(), Check("ok")), "expected two result sets, got more." },
    };

    [Theory(DisplayName = "any other answer throws MaintenanceUnexpectedResponseException naming IntegrityCheck and the shape")]
    [MemberData(nameof(Unexpected))]
    public async Task Unrecognised(string name, DataTableReader reader, string detail)
    {
        var thrown = await Assert.ThrowsAsync<MaintenanceUnexpectedResponseException>(() => Read(reader));

        Assert.Equal(MaintenanceOperation.IntegrityCheck, thrown.Operation);
        Assert.EndsWith(detail, thrown.Message, StringComparison.Ordinal);
        Assert.NotEmpty(name);
    }
}
