using Xunit;

namespace Neemle.OrmLite.Tests.Unit;

// §803 provenance: ORML-130 FULL pass 2 round 2 (reviewer-authored; placed unchanged).
// Admitted by ORML-233 (the user ruled that the last lock call wins); it was HELD under §803.8 until that ruling.
public sealed class LockStrengthRound2Tests
{
    [Fact]
    public void ForUpdate_with_wait_replaces_the_previous_lock_strength()
    {
        var sql = Model.Branches(Model.Pg())
            .ForNoKeyUpdate(LockWait.SkipLocked)
            .ForUpdate(LockWait.NoWait)
            .RenderSelect();

        Assert.Equal(
            "SELECT * FROM \"branches\" FOR UPDATE NOWAIT",
            sql);
    }
}
