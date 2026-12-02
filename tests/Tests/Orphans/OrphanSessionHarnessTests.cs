using Xunit;

namespace Neemle.OrmLite.Tests.Orphans;

// ORML-152: the harness proves itself on a real server before three tests rely on it. Server-only: OrphanSessionHarness
// skips without ORMLITE_TEST_POSTGRES, the class is listed in tests/skip-witness.txt, so an unusable server fails the
// skip gate instead of skipping.
[Collection("Graph")]
public sealed class OrphanSessionHarnessTests
{
    [SkippableFact]
    public async Task A_writer_shows_a_transaction_id_in_its_own_database_and_no_session_or_database_is_left()
    {
        string a = "", b = "";
        var failure = await Record.ExceptionAsync(async () =>
        {
            await using var harness = await OrphanSessionHarness.OpenAsync();
            (a, b) = (harness.AName, harness.BName);
            Assert.NotEqual(a, b);
            await using var inB = await harness.OpenWriterAsync(harness.BName);
            await using var inA = await harness.OpenWriterAsync(harness.AName);
            await harness.AssertHoldingAsync(inB, b);
            await harness.AssertHoldingAsync(inA, a);
            Assert.Equal(1, await inB.OwnValueAsync());
            throw new InvalidOperationException("the body failed");
        });
        Assert.IsType<InvalidOperationException>(failure);
        Assert.False(string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b));

        await using var monitor = await OrphanSessionHarness.OpenAsync();
        Assert.Equal(0L, await monitor.CountAsync(
            "SELECT count(*) FROM pg_catalog.pg_database WHERE datname IN ('" + a + "','" + b + "')"));
        Assert.Equal(0L, await monitor.CountAsync(
            "SELECT count(*) FROM pg_catalog.pg_stat_activity WHERE datname IN ('" + a + "','" + b + "')"));
    }

    [SkippableFact]
    public async Task The_precondition_fails_for_a_writer_that_has_not_written()
    {
        await using var harness = await OrphanSessionHarness.OpenAsync();
        await using var idle = await harness.OpenWriterAsync(harness.BName, write: false);
        var refused = await Assert.ThrowsAnyAsync<Xunit.Sdk.XunitException>(
            () => harness.AssertHoldingAsync(idle, harness.BName));
        Assert.Contains("no transaction id", refused.Message, StringComparison.Ordinal);
    }

    [SkippableFact]
    public async Task The_precondition_fails_for_a_writer_in_the_wrong_database()
    {
        await using var harness = await OrphanSessionHarness.OpenAsync();
        await using var writer = await harness.OpenWriterAsync(harness.BName);
        await Assert.ThrowsAnyAsync<Xunit.Sdk.XunitException>(
            () => harness.AssertHoldingAsync(writer, harness.AName));
    }
}
