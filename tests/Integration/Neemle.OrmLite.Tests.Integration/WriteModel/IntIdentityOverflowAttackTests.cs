// §803 FULL proposal (ORML-119/120/121/127, FULL, round 1); placed unchanged except mechanical fixes for QA execution.
using System.Threading.Tasks;
using Neemle.OrmLite.Generated;
using Neemle.OrmLite.Tests.Integration.Model;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.WriteModel;

public sealed class IntIdentityOverflowAttackTests(SqliteEngine engine)
    : IClassFixture<SqliteEngine>
{
    [Fact]
    public async Task Int_identity_overflow_must_not_commit_an_unaddressable_row()
    {
        await engine.ScalarAsync(
            "INSERT INTO it_seats (id, \"row\") " +
            "VALUES (2147483647, 'boundary')");

        var seat = new Seat { Row = "unaddressable" };

        var error = await Record.ExceptionAsync(() =>
            SeatOrm.InsertAsync(engine.Db, seat));

        Assert.NotNull(error);
        Assert.Equal(0, seat.Id);
        Assert.Equal(0L, await engine.ScalarAsync(
            "SELECT COUNT(*) FROM it_seats " +
            "WHERE \"row\" = 'unaddressable'"));
    }
}
