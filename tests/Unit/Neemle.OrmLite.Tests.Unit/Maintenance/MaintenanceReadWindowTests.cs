using System.Collections.Concurrent;
using System.Diagnostics;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Maintenance;

// ORML-506, ADR 02f12522 v2 D5: the provider's read of a maintenance answer runs while the reader is still open, and
// the library disposes the reader only after the read. One operation (the integrity check) suffices: the library's
// one RunMaintenanceAsync Answer serves all five. The double observes its OWN state at the moment the provider
// touches it, so the oracle is not derived from the library's code.
//
// ADR D6: a listener without a sink still gets the orm.statement activity, spanning the read. Mutant 'StartActivity
// only when _sink is not null' (OrmDiagnostics.RunAsync) turns that test red. NAMED RESIDUAL: the other form, Lease()
// gated by OrmDiagnostics.Possible, is not killable here: its s_active flag is process-sticky (set by any sink-bearing
// context, never cleared) and the listener makes Possible true anyway. This test claims no more than the RunAsync gate.
public sealed class MaintenanceReadWindowTests
{
    [Fact(DisplayName = "the provider's read runs while the reader is open, and the reader is disposed after it")]
    public async Task Reader_is_open_when_the_provider_reads()
    {
        var rig = Rig.Of(j => new ScriptedProvider(j) { AdvancesResultSet = true });
        var reader = new ScriptedReader(rig.Journal);
        rig.Ops.Answer = () => reader;

        await rig.Maintenance.CheckIntegrityAsync();

        Assert.False(reader.ClosedAtNextResult);
        Assert.True(reader.IsClosed);
    }

    [Fact(DisplayName = "a listener with no sink still gets one orm.statement activity, stopped after the read")]
    public async Task Activity_without_a_sink_spans_the_read()
    {
        var rig = Rig.Of(withSink: false);
        var sourceName = "Neemle.OrmLite.Tests.Unit.Maintenance.NoSink." + Guid.NewGuid().ToString("N");
        using var testSource = new ActivitySource(sourceName);
        var stopped = new ConcurrentQueue<(object? Operation, IReadOnlyList<string> Journal)>();
        ActivityTraceId? trace = null;
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == "Neemle.OrmLite" || source.Name == sourceName,
            Sample = static (ref ActivityCreationOptions<ActivityContext> _) =>
                ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activity =>
            {
                if (activity.OperationName == "orm.statement" && activity.TraceId == trace)
                    stopped.Enqueue((activity.GetTagItem("orm.operation"), [.. rig.Journal.Entries]));
            },
        };
        ActivitySource.AddActivityListener(listener);
        using var root = testSource.StartActivity("root");
        Assert.NotNull(root);
        trace = root.TraceId;

        await rig.Maintenance.CheckpointAsync();

        var only = Assert.Single(stopped);
        Assert.Equal("Checkpoint", only.Operation);
        Assert.Contains("read", only.Journal);
        Assert.Empty(rig.Sink.Statements);
    }
}
