// Origin (803 provenance): (ORML-291, FULL, round 1). Proposed by the cross-agent attack review and placed unchanged apart from this header and the path.
using System.Linq;
using System.Threading.Tasks;
using Neemle.OrmLite;
using Neemle.OrmLite.Tests.Integration.DataOps;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.TableReads;

public sealed class TableReadUnicodeViewTests
{
    [Fact]
    public async Task A_unicode_distinct_view_is_refused()
    {
        await using var db = await DataOpDb.OpenAsync("sqlite");
        await db.Scratch.ExecuteAsync(
            "CREATE TABLE \"é\" (v TEXT);"
            + "INSERT INTO \"é\" VALUES ('table-row');"
            + "CREATE TABLE tr_private (v TEXT);"
            + "INSERT INTO tr_private VALUES ('private-row');"
            + "CREATE VIEW \"É\" AS SELECT v FROM tr_private");

        var before = db.Sink.Statements.Count(
            s => s.Kind == StatementKind.Read);

        var error = await Assert.ThrowsAsync<TableReadException>(
            () => db.Db.ReadTableAsync("É"));

        Assert.Equal(TableReadError.UnknownTable, error.Error);
        Assert.Equal(before, db.Sink.Statements.Count(
            s => s.Kind == StatementKind.Read));
    }
}
