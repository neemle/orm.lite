using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Maintenance;

// D15.2: a provider that checkpoints before VACUUM runs the fixed pair under one gate entry on one connection.
public sealed class MaintenanceVacuumPairTests
{
    [Fact(DisplayName = "a Busy checkpoint stops the pair: the result is Busy and VACUUM is not sent")]
    public async Task Busy_stops()
    {
        var rig = Rig.Of(j => new ScriptedProvider(j) { CheckpointsBeforeVacuum = true });
        rig.Scripted.Checkpoints.Enqueue(MaintenanceStatus.Busy);

        var result = await rig.Maintenance.VacuumAsync();

        Assert.Equal(MaintenanceStatus.Busy, result.Status);
        Assert.Equal(["gate", "open:ops", "execute:checkpoint", "read", "close", "dispose-connection", "gate-release"], rig.Journal.Entries);
    }

    [Fact(DisplayName = "a Completed checkpoint continues to VACUUM under the same gate entry and on the same connection")]
    public async Task Completed_continues()
    {
        var rig = Rig.Of(j => new ScriptedProvider(j) { CheckpointsBeforeVacuum = true });
        rig.Scripted.Checkpoints.Enqueue(MaintenanceStatus.Completed);

        var result = await rig.Maintenance.VacuumAsync();

        Assert.Equal(MaintenanceStatus.Completed, result.Status);
        Assert.Equal(
            ["gate", "open:ops", "execute:checkpoint", "read", "execute:vacuum", "close", "dispose-connection", "gate-release"],
            rig.Journal.Entries);
        Assert.Single(rig.Ops.Connections);
    }

    [Fact(DisplayName = "each command of the pair is one Maintenance event tagged Vacuum")]
    public async Task Two_events()
    {
        var rig = Rig.Of(j => new ScriptedProvider(j) { CheckpointsBeforeVacuum = true });

        await rig.Maintenance.VacuumAsync();

        Assert.Equal(["checkpoint", "vacuum"], rig.Sink.Statements.Select(s => s.Text));
        Assert.All(rig.Sink.Statements, s => Assert.Equal(MaintenanceOperation.Vacuum, s.Operation));
        Assert.All(rig.Sink.Statements, s => Assert.Equal(StatementKind.Maintenance, s.Kind));
    }

    [Fact(DisplayName = "a failing checkpoint read is the Error of the one event, and VACUUM is not sent")]
    public async Task Failing_checkpoint_read_stops_the_pair()
    {
        var failure = new MaintenanceUnexpectedResponseException(MaintenanceOperation.Vacuum, "scripted");
        var rig = Rig.Of(j => new ScriptedProvider(j) { CheckpointsBeforeVacuum = true, ReadFailure = failure });

        var thrown = await Assert.ThrowsAsync<MaintenanceUnexpectedResponseException>(() =>
            rig.Maintenance.VacuumAsync());

        Assert.Same(failure, thrown);
        Assert.Equal(["execute:checkpoint"], rig.Executed);
        var statement = Assert.Single(rig.Sink.Statements);
        Assert.Equal("checkpoint", statement.Text);
        Assert.Equal(MaintenanceOperation.Vacuum, statement.Operation);
        Assert.Same(failure, statement.Error);
        Assert.Equal(OrmLogLevel.Error, statement.Level);
    }

    [Fact(DisplayName = "a provider that does not checkpoint first sends VACUUM alone")]
    public async Task Vacuum_alone()
    {
        var rig = Rig.Of();

        var result = await rig.Maintenance.VacuumAsync();

        Assert.Equal(MaintenanceStatus.Completed, result.Status);
        Assert.Equal(["execute:vacuum"], rig.Executed);
    }
}
