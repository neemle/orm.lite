using System.Data;
using Neemle.OrmLite.Sqlite;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Maintenance;

// D15.3: SQLite reads its checkpoint's one row (busy, log, checkpointed); anything it does not recognise is unexpected.
public sealed class SqliteCheckpointReaderTests
{
    private static IMaintenanceProvider Sqlite => SqliteProvider.Instance;

    internal static DataTableReader Rows(Type[] columns, params object?[][] rows)
    {
        var table = new DataTable();
        foreach (var (type, i) in columns.Select((t, i) => (t, i))) table.Columns.Add("c" + i, type).AllowDBNull = true;
        foreach (var row in rows) table.Rows.Add(row.Select(v => v ?? DBNull.Value).ToArray());
        return new DataTableReader(table);
    }

    private static readonly Type[] Three = [typeof(long), typeof(long), typeof(long)];

    [Theory(DisplayName = "busy=1 is Busy; busy=0 with every frame checkpointed is Completed, -1/-1 (no WAL) included")]
    [InlineData(0L, 5L, 5L, MaintenanceStatus.Completed)]
    [InlineData(0L, 0L, 0L, MaintenanceStatus.Completed)]
    [InlineData(0L, -1L, -1L, MaintenanceStatus.Completed)]
    [InlineData(1L, 5L, 2L, MaintenanceStatus.Busy)]
    [InlineData(1L, -1L, -1L, MaintenanceStatus.Busy)]
    public async Task Recognised(long busy, long log, long checkpointed, MaintenanceStatus status) =>
        Assert.Equal(status, await Sqlite.ReadCheckpointAsync(Rows(Three, [busy, log, checkpointed]), default));

    public static TheoryData<string, DataTableReader, string> Unexpected() => new()
    {
        { "busy=2", Rows(Three, [2L, 0L, 0L]), "busy=2, log=0, checkpointed=0." },
        { "busy=-1", Rows(Three, [-1L, 0L, 0L]), "busy=-1, log=0, checkpointed=0." },
        { "frames left without busy", Rows(Three, [0L, 5L, 3L]), "busy=0, log=5, checkpointed=3." },
        { "two columns", Rows([typeof(long), typeof(long)], [0L, 0L]), "expected 3 columns, got 2." },
        { "four columns", Rows([typeof(long), typeof(long), typeof(long), typeof(long)], [0L, 0L, 0L, 0L]),
            "expected 3 columns, got 4." },
        { "no row", Rows(Three), "expected one row, got none." },
        { "two rows", Rows(Three, [0L, 0L, 0L], [0L, 0L, 0L]), "expected one row, got more." },
        { "text", Rows([typeof(string), typeof(long), typeof(long)], ["0", 0L, 0L]), "column 0 is not an integer." },
        { "null", Rows(Three, [0L, null, 0L]), "column 1 is not an integer." },
        { "real", Rows([typeof(long), typeof(long), typeof(double)], [0L, 0L, 0.0]), "column 2 is not an integer." },
        { "a second result set", Sets(Rows(Three, [0L, 0L, 0L]), Rows([typeof(long)], [1L])),
            "expected one result set, got more." },
    };

    // A reader over the result sets of the given single-set readers.
    private static DataTableReader Sets(params DataTableReader[] readers) =>
        new(readers.Select(r =>
        {
            var table = new DataTable();
            table.Load(r);
            return table;
        }).ToArray());

    [Theory(DisplayName = "any other answer throws MaintenanceUnexpectedResponseException naming Checkpoint and the" +
        " shape")]
    [MemberData(nameof(Unexpected))]
    public async Task Unrecognised(string name, DataTableReader reader, string detail)
    {
        var thrown = await Assert.ThrowsAsync<MaintenanceUnexpectedResponseException>(() =>
            Sqlite.ReadCheckpointAsync(reader, default).AsTask());

        Assert.Equal(MaintenanceOperation.Checkpoint, thrown.Operation);
        Assert.EndsWith(detail, thrown.Message, StringComparison.Ordinal);
        Assert.NotEmpty(name);
    }
}
