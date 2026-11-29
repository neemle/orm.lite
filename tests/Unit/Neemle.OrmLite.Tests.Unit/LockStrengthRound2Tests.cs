using Xunit;

namespace Neemle.OrmLite.Tests.Unit;

// §803 provenance: ORML-130 FULL pass 2 round 2 (reviewer-authored; placed unchanged).
// HELD (§803.8): fails on the current code; passing it amends the recorded lock-strength precedence
// (tests/Tests/Nodes/QueryTreeTests.cs, the key-preserving lock wins). Routing record: ORML-233.
public sealed class LockStrengthRound2Tests
{
    [Fact(Skip = "HELD: ORML-233 (lock-strength precedence awaits a design decision)")]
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
