using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Maintenance;

// D15.2 step 1: a request is validated before anything else, the capability included.
public sealed class MaintenanceValidationTests
{
    [Theory(DisplayName = "a timeout of zero or less throws ArgumentOutOfRangeException naming Timeout, before the" +
        " capability and with nothing touched")]
    [InlineData(0)]
    [InlineData(-1)]
    public async Task Timeout_must_be_positive(double seconds)
    {
        var portless = Rig.Portless();
        var rig = Rig.Of();
        var request = new CheckpointRequest { Timeout = TimeSpan.FromSeconds(seconds) };

        var refused = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            portless.Maintenance.CheckpointAsync(request));
        var again = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            rig.Maintenance.CheckpointAsync(request));

        Assert.Equal("Timeout", refused.ParamName);
        Assert.Equal("Timeout", again.ParamName);
        Assert.Empty(portless.Journal.Entries);
        Assert.Empty(rig.Journal.Entries);
    }

    private static async Task<int> CommandTimeoutOf(TimeSpan timeout)
    {
        var rig = Rig.Of();
        await rig.Maintenance.CheckpointAsync(new CheckpointRequest { Timeout = timeout });
        return rig.Ops.Commands.Single().CommandTimeout;
    }

    [Theory(DisplayName = "the request's timeout becomes CommandTimeout in whole seconds rounded up")]
    [InlineData(1, 1)]
    [InlineData(1000, 1)]
    [InlineData(1001, 2)]
    [InlineData(59_999, 60)]
    public async Task Timeout_rounds_up(long milliseconds, int seconds) =>
        Assert.Equal(seconds, await CommandTimeoutOf(TimeSpan.FromMilliseconds(milliseconds)));

    [Fact(DisplayName = "the rounding is exact in ticks: one tick over a whole number of seconds is one second more")]
    public async Task Timeout_rounds_up_exactly()
    {
        Assert.Equal(1_000_000_001, await CommandTimeoutOf(TimeSpan.FromTicks(10_000_000_000_000_001L)));
        Assert.Equal(1_000_000_000, await CommandTimeoutOf(TimeSpan.FromTicks(10_000_000_000_000_000L)));
        Assert.Equal(2, await CommandTimeoutOf(TimeSpan.FromTicks(10_000_001L)));
    }

    [Fact(DisplayName = "a timeout beyond int.MaxValue seconds is int.MaxValue")]
    public async Task Timeout_clamps() => Assert.Equal(int.MaxValue, await CommandTimeoutOf(TimeSpan.MaxValue));
}
