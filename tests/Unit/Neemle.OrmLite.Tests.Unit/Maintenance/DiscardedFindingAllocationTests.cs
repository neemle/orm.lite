// §803 FULL proposal (ORML-138, FULL pass, round 1); placed unchanged.
using System;
using System.Data;
using Neemle.OrmLite.Sqlite;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Maintenance;

public sealed class DiscardedFindingAllocationTests
{
    [Fact]
    public void Discarded_findings_should_not_allocate_formatted_messages()
    {
        // Warm both paths before measuring.
        _ = Measure(8);
        _ = Measure(2048);

        var shortNames = Measure(8);
        var longNames = Measure(2048);

        // Allows the larger retained finding and substantial fixed overhead.
        // HEAD instead formats all 2048 findings: roughly 16 MB extra.
        Assert.True(
            longNames <= shortNames + 128 * 1024,
            $"Short names allocated {shortNames:N0} bytes; " +
            $"long names allocated {longNames:N0} bytes with MaxFindings=1.");
    }

    private static long Measure(int nameLength)
    {
        using var integrity = new DataTable();
        integrity.Columns.Add("message", typeof(string));
        integrity.Rows.Add("ok");

        using var foreignKeys = new DataTable();
        foreignKeys.Columns.Add("table", typeof(string));
        foreignKeys.Columns.Add("rowid", typeof(long));
        foreignKeys.Columns.Add("parent", typeof(string));
        foreignKeys.Columns.Add("fkid", typeof(long));

        var name = new string('t', nameLength);
        for (var i = 0; i < 2048; i++)
            foreignKeys.Rows.Add(name, (long)i, name, 0L);

        using var reader = new DataTableReader(
            new[] { integrity, foreignKeys });
        var provider = SqliteProvider.Instance;

        // DataTableReader completes its asynchronous reads synchronously,
        // keeping this allocation measurement on one thread.
        var before = GC.GetAllocatedBytesForCurrentThread();
        var result = provider.ReadIntegrityCheckAsync(reader, 1, default)
            .GetAwaiter().GetResult();
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        Assert.Equal(MaintenanceStatus.IssuesFound, result.Status);
        Assert.Single(result.Findings);
        Assert.True(result.Truncated);
        return allocated;
    }
}
