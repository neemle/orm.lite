using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Maintenance;

// D15.2 step 1: a request is validated before anything else, the capability included.
public sealed class MaintenanceValidationTests
{
    public static TheoryData<string, double> BadTimeouts()
    {
        var data = new TheoryData<string, double>();
        foreach (var (name, _) in Fixtures.Operations)
        {
            data.Add(name, 0);
            data.Add(name, -1);
        }
        return data;
    }

    private static Task Call(OrmMaintenance m, string name, TimeSpan timeout) => name switch
    {
        "CheckpointAsync" => m.CheckpointAsync(new CheckpointRequest { Timeout = timeout }),
        "VacuumAsync" => m.VacuumAsync(new VacuumRequest { Timeout = timeout }),
        "AnalyzeAsync" => m.AnalyzeAsync(new AnalyzeRequest { Timeout = timeout }),
        "ReindexAsync" => m.ReindexAsync(new ReindexRequest { Timeout = timeout }),
        _ => m.CheckIntegrityAsync(new IntegrityCheckRequest { Timeout = timeout }),
    };

    [Theory(DisplayName = "a timeout of zero or less throws ArgumentOutOfRangeException naming Timeout, before the capability and with nothing touched")]
    [MemberData(nameof(BadTimeouts))]
    public async Task Timeout_must_be_positive(string operation, double seconds)
    {
        var portless = Rig.Portless();
        var rig = Rig.Of();

        var refused = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => Call(portless.Maintenance, operation, TimeSpan.FromSeconds(seconds)));
        var again = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => Call(rig.Maintenance, operation, TimeSpan.FromSeconds(seconds)));

        Assert.Equal("Timeout", refused.ParamName);
        Assert.Equal("Timeout", again.ParamName);
        Assert.Empty(portless.Journal.Entries);
        Assert.Empty(rig.Journal.Entries);
    }

    [Theory(DisplayName = "MaxFindings outside 1..10 000 throws ArgumentOutOfRangeException naming MaxFindings, before the capability")]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(10_001)]
    [InlineData(int.MinValue)]
    public async Task MaxFindings_is_bounded(int max)
    {
        var portless = Rig.Portless();

        var refused = await Assert.ThrowsAsync<ArgumentOutOfRangeException>(
            () => portless.Maintenance.CheckIntegrityAsync(new IntegrityCheckRequest { MaxFindings = max }));

        Assert.Equal("MaxFindings", refused.ParamName);
        Assert.Empty(portless.Journal.Entries);
    }

    [Theory(DisplayName = "MaxFindings 1 and 10 000 are accepted and reach the provider's reader")]
    [InlineData(1)]
    [InlineData(10_000)]
    public async Task MaxFindings_bounds_are_inclusive(int max)
    {
        var rig = Rig.Of();

        await rig.Maintenance.CheckIntegrityAsync(new IntegrityCheckRequest { MaxFindings = max });

        Assert.Equal(max, rig.Scripted.MaxFindingsRead);
        Assert.Equal(["execute:integrity " + max], rig.Executed);
    }

    [Fact(DisplayName = "MaxFindings defaults to 100 and its limit is 10 000")]
    public void MaxFindings_default()
    {
        Assert.Equal(100, new IntegrityCheckRequest().MaxFindings);
        Assert.Equal(10_000, IntegrityCheckRequest.MaxFindingsLimit);
    }

    [Fact(DisplayName = "a REINDEX naming both a table and an index throws ArgumentException before anything else")]
    public async Task Reindex_names_one_target()
    {
        var portless = Rig.Portless();
        var request = new ReindexRequest { Table = Fixtures.Table("notes"), Index = Fixtures.Index("ix_notes"), Timeout = TimeSpan.Zero };

        var refused = await Assert.ThrowsAsync<ArgumentException>(() => portless.Maintenance.ReindexAsync(request));

        Assert.Equal(typeof(ArgumentException), refused.GetType());
        Assert.Equal("request", refused.ParamName);
        Assert.Empty(portless.Journal.Entries);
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
