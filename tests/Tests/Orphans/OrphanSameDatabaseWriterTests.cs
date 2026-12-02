using Xunit;

namespace Neemle.OrmLite.Tests.Orphans;

// ORML-152, AC-152-02: the control beside F3_Unrelated_writer_must_not_disable_soft_replacement (which stays HELD, and is
// not edited). A writer holding an open UPDATE of an unrelated table in the SAME database still stops history-backed
// SoftDelete: an uncommitted catalog row of another transaction leaves no lock and looks like plain DML, so the check
// cannot tell it apart; admitting it needs the opt-in contract of ORML-448. Server-only, listed in tests/skip-witness.txt.
[Collection("Graph")]
public sealed class OrphanSameDatabaseWriterTests
{
    [SkippableFact]
    public async Task A_writer_open_in_the_same_database_still_refuses_the_replacement_until_it_ends()
    {
        await using var harness = await OrphanSessionHarness.OpenAsync();
        await OrphanSoftScenario.SeedAsync(harness.A);
        await using var writer = await harness.OpenWriterAsync(harness.AName);
        await harness.AssertHoldingAsync(writer, harness.AName);

        var refused = Assert.IsType<OrphanException>(
            await Record.ExceptionAsync(() => OrphanSoftScenario.ReplaceAsync(harness.A)));
        Assert.Equal((OrphanError.UnverifiedEffects, OrphanOutcome.RolledBack), (refused.Error, refused.Outcome));
        // Refused before any replacement mutation: the rows are as seeded and no history row exists.
        await OrphanSoftScenario.AssertUntouchedAsync(harness.A);
        await harness.AssertHoldingAsync(writer, harness.AName);

        await writer.DisposeAsync();
        await OrphanSoftScenario.AssertCommittedAsync(harness.A, await OrphanSoftScenario.ReplaceAsync(harness.A));
    }
}
