namespace Neemle.OrmLite.Tests.Unit.Exclusive;

public sealed class TransactionTraceWithoutSinkTests
{
    [Fact(DisplayName = "once diagnostics are possible in the process, a leased connection without a sink still begins no"
        + " transaction trace")]
    public async Task A_lease_without_a_sink_begins_no_trace()
    {
        var withSink = GateRig.Of();
        await using var withoutSink =
            new GatedDataSource(withSink.Provider, withSink.Request, withSink.Background, withSink.Ops);
        await using var connection = await withoutSink.OpenConnectionAsync();
        var lease = GatedDataSource.LeaseOf(connection);

        Assert.True(OrmDiagnostics.Possible);
        Assert.NotNull(lease);
        Assert.Null(TransactionTrace.Begin(connection));
        Assert.Null(lease.Transaction);
    }
}
