using System.Diagnostics;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Maintenance;

// D15.2 step 5: one diagnosed event per command, kind Maintenance with the operation tag, and no connection text.
public sealed class MaintenanceDiagnosticsTests
{
    public static TheoryData<string, MaintenanceOperation, string> Operations() => new()
    {
        { "CheckpointAsync", MaintenanceOperation.Checkpoint, "checkpoint" },
        { "VacuumAsync", MaintenanceOperation.Vacuum, "vacuum" },
        { "AnalyzeAsync", MaintenanceOperation.Analyze, "analyze *" },
        { "ReindexAsync", MaintenanceOperation.Reindex, "reindex *" },
        { "CheckIntegrityAsync", MaintenanceOperation.IntegrityCheck, "integrity 100" },
    };

    [Theory(DisplayName = "each call reports exactly one Maintenance event naming its operation, with the provider's text and no connection-string text")]
    [MemberData(nameof(Operations))]
    public async Task One_event(string operation, MaintenanceOperation tag, string text)
    {
        var rig = Rig.Of();

        await Fixtures.Call(operation)(rig.Maintenance, default);

        var statement = Assert.Single(rig.Sink.Statements);
        Assert.Equal(StatementKind.Maintenance, statement.Kind);
        Assert.Equal(tag, statement.Operation);
        Assert.Equal(text, statement.Text);
        Assert.Equal("scripted", statement.Provider);
        Assert.Null(statement.Error);
        Assert.DoesNotContain("secret", statement.ToString(), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a failed command is still one event, carrying the native error")]
    public async Task Failed_event()
    {
        var failure = new InvalidOperationException("execute");
        var rig = Rig.Of();
        rig.Ops.ExecuteFailure = failure;

        await Assert.ThrowsAsync<InvalidOperationException>(() => rig.Maintenance.AnalyzeAsync());

        var statement = Assert.Single(rig.Sink.Statements);
        Assert.Same(failure, statement.Error);
        Assert.Equal(MaintenanceOperation.Analyze, statement.Operation);
    }

    [Fact(DisplayName = "the statement activity carries the operation's name in the orm.operation tag")]
    public async Task Activity_tag()
    {
        var rig = Rig.Of();
        var tags = new List<object?>();
        using var listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == "Neemle.OrmLite",
            Sample = static (ref ActivityCreationOptions<ActivityContext> _) => ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = activity => tags.Add(activity.GetTagItem("orm.operation")),
        };
        ActivitySource.AddActivityListener(listener);

        await rig.Maintenance.CheckpointAsync();

        Assert.Contains("Checkpoint", tags);
    }

    [Fact(DisplayName = "a source outside the library's gated data source runs the command with no event")]
    public async Task Ungated_source()
    {
        var journal = new Journal();
        var provider = new ScriptedProvider(journal);
        var source = new FakeSource("plain", journal);
        var maintenance = new OrmContext(source, provider).Maintenance;

        var result = await maintenance.CheckpointAsync();

        Assert.Equal(MaintenanceStatus.Completed, result.Status);
        Assert.Equal(["gate", "open:plain", "execute:checkpoint", "read", "close", "dispose-connection", "gate-release"], journal.Entries);
    }
}
