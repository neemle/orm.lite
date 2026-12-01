// §803 FULL proposal (ORML-138, FULL pass, round 2); placed unchanged.
using Microsoft.Data.Sqlite;
using Neemle.OrmLite.Sqlite;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.Maintenance;

public sealed class DiscardedSqliteIdentifierAllocationTests
{
    [Fact]
    public async Task Discarded_fk_names_should_not_be_materialized()
    {
        var shortNames = await MeasureAsync(8);
        var longNames = await MeasureAsync(2048);

        // Allows retained text and substantial fixed overhead.
        // Decoding two long names for every discarded row exceeds this.
        Assert.True(
            longNames <= shortNames + 1024 * 1024,
            $"Short names allocated {shortNames:N0} bytes; " +
            $"long names allocated {longNames:N0} bytes with MaxFindings=1.");
    }

    private static async Task<long> MeasureAsync(int nameLength)
    {
        await using var db = await SqliteDatabase.WalAsync();
        await using var connection = await db.RawAsync();

        // These identifiers contain only locally generated ASCII letters.
        var child = new string('c', nameLength);
        var parent = new string('p', nameLength);

        await Sql.ExecAsync(connection, "PRAGMA foreign_keys=OFF");
        await Sql.ExecAsync(
            connection,
            $"CREATE TABLE \"{parent}\" (id INTEGER PRIMARY KEY)");
        await Sql.ExecAsync(
            connection,
            $"CREATE TABLE \"{child}\" " +
            $"(id INTEGER PRIMARY KEY, parent_id INTEGER " +
            $"REFERENCES \"{parent}\" (id))");
        await Sql.ExecAsync(
            connection,
            "WITH RECURSIVE n(i) AS " +
            "(SELECT 1 UNION ALL SELECT i + 1 FROM n WHERE i < 2048) " +
            $"INSERT INTO \"{child}\" (id, parent_id) SELECT i, i FROM n");

        // Warm the same reader path and schema before measuring.
        _ = await ReadAndMeasureAsync(connection);
        return await ReadAndMeasureAsync(connection);
    }

    private static async Task<long> ReadAndMeasureAsync(
        SqliteConnection connection)
    {
        var provider = SqliteProvider.Instance;
        await using var command = connection.CreateCommand();
        command.CommandText = provider.RenderIntegrityCheck(1);
        await using var reader = await command.ExecuteReaderAsync();

        // This driver's reader operations complete synchronously.
        // Setup, SQL preparation, and assertions are outside measurement.
        var thread = Environment.CurrentManagedThreadId;
        var before = GC.GetAllocatedBytesForCurrentThread();

        var result = await provider.ReadIntegrityCheckAsync(
            reader, 1, default);

        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(thread, Environment.CurrentManagedThreadId);
        Assert.Equal(MaintenanceStatus.IssuesFound, result.Status);
        Assert.Single(result.Findings);
        Assert.True(result.Truncated);
        return allocated;
    }
}
