using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Maintenance;

// D15.2: ct and the timeout go to the driver; every exception propagates as the same instance and everything is
// released.
public sealed class MaintenancePassThroughTests
{
    [Fact(DisplayName = "the caller's token reaches the gate, the open, the command and the provider's read")]
    public async Task Token_passes_through()
    {
        var rig = Rig.Of();
        using var cts = new CancellationTokenSource();

        await rig.Maintenance.CheckpointAsync(ct: cts.Token);

        Assert.Equal(cts.Token, rig.Scripted.GateToken);
        Assert.Equal(cts.Token, rig.Ops.Connections[0].OpenToken);
        Assert.Equal(cts.Token, rig.Ops.Commands[0].ExecuteToken);
        Assert.Equal(cts.Token, rig.Scripted.ReadToken);
    }

    [Fact(DisplayName = "the request's timeout is set as CommandTimeout on every command, rounded up to whole seconds")]
    public async Task Timeout_is_the_command_timeout()
    {
        var rig = Rig.Of();
        var timeout = TimeSpan.FromMilliseconds(1200);

        await rig.Maintenance.CheckpointAsync(new CheckpointRequest { Timeout = timeout });

        Assert.NotEmpty(rig.Ops.Commands);
        Assert.All(rig.Ops.Commands, c => Assert.Equal(2, c.CommandTimeout));
    }

    [Fact(DisplayName = "without a timeout CommandTimeout is left to the driver")]
    public async Task No_timeout_keeps_the_driver_default()
    {
        var rig = Rig.Of();

        await rig.Maintenance.CheckpointAsync();

        Assert.All(rig.Ops.Commands, c => Assert.False(c.TimeoutSet));
    }

    [Fact(DisplayName = "a token already cancelled throws OperationCanceledException with no gate, open or command")]
    public async Task Pre_cancelled()
    {
        var rig = Rig.Of();
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        var thrown = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            rig.Maintenance.CheckpointAsync(ct: cts.Token));

        Assert.Equal(cts.Token, thrown.CancellationToken);
        Assert.Empty(rig.Journal.Entries);
    }

    [Fact(DisplayName = "an exception from the gate propagates as the same instance, and nothing is opened")]
    public async Task Gate_failure()
    {
        var failure = new TimeoutException("gate");
        var rig = Rig.Of(j => new ScriptedProvider(j) { GateFailure = failure });

        var thrown = await Assert.ThrowsAsync<TimeoutException>(() => rig.Maintenance.CheckpointAsync());

        Assert.Same(failure, thrown);
        Assert.Equal(["gate"], rig.Journal.Entries);
    }

    [Fact(DisplayName = "an exception from the open propagates as the same instance, and the gate is released")]
    public async Task Open_failure()
    {
        var failure = new InvalidOperationException("open");
        var rig = Rig.Of();
        rig.Ops.OpenFailure = failure;

        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(() => rig.Maintenance.CheckpointAsync());

        Assert.Same(failure, thrown);
        Assert.Equal(["gate", "open:ops", "dispose-connection", "gate-release"], rig.Journal.Entries);
    }

    [Fact(DisplayName = "an exception from the command propagates as the same instance after one execute, and" +
        " everything is released")]
    public async Task Execute_failure()
    {
        var failure = new InvalidOperationException("execute");
        var rig = Rig.Of();
        rig.Ops.ExecuteFailure = failure;

        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(() => rig.Maintenance.CheckpointAsync());

        Assert.Same(failure, thrown);
        Assert.Single(rig.Executed);
        Assert.True(rig.Ops.Commands[0].IsDisposed);
        Assert.True(rig.Ops.Connections[0].IsDisposed);
        Assert.Equal(1, rig.Journal.Count("gate-release"));
        Assert.Equal(rig.Journal.Count("gate"), rig.Journal.Count("gate-release"));
    }

    [Fact(DisplayName = "an exception from the provider's read propagates as the same instance, and the reader," +
        " command, connection and gate are released")]
    public async Task Read_failure()
    {
        var failure = new MaintenanceUnexpectedResponseException(MaintenanceOperation.Checkpoint, "scripted");
        var rig = Rig.Of(j => new ScriptedProvider(j) { ReadFailure = failure });

        var thrown = await Assert.ThrowsAsync<MaintenanceUnexpectedResponseException>(() =>
            rig.Maintenance.CheckpointAsync());

        Assert.Same(failure, thrown);
        Assert.Single(rig.Executed);
        Assert.True(rig.Ops.Commands[0].Reader!.IsClosed);
        Assert.True(rig.Ops.Commands[0].IsDisposed);
        Assert.True(rig.Ops.Connections[0].IsDisposed);
        Assert.Equal(rig.Journal.Count("gate"), rig.Journal.Count("gate-release"));
        // ORML-295: the read is part of the statement, so the one event carries the exception the caller got.
        var statement = Assert.Single(rig.Sink.Statements);
        Assert.Same(failure, statement.Error);
        Assert.Equal(StatementKind.Maintenance, statement.Kind);
        Assert.Equal(MaintenanceOperation.Checkpoint, statement.Operation);
        Assert.Equal(OrmLogLevel.Error, statement.Level);
    }

    [Fact(DisplayName = "on success the reader, command and connection are released")]
    public async Task Success_releases()
    {
        var rig = Rig.Of();

        await rig.Maintenance.CheckpointAsync();

        Assert.True(rig.Ops.Commands[0].Reader!.IsClosed);
        Assert.True(rig.Ops.Commands[0].IsDisposed);
        Assert.True(rig.Ops.Connections[0].IsDisposed);
    }

    [Fact(DisplayName = "the provider's answer is the result: Busy from the checkpoint")]
    public async Task Answer_is_the_result()
    {
        var rig = Rig.Of();
        rig.Scripted.Checkpoints.Enqueue(MaintenanceStatus.Busy);

        var checkpoint = await rig.Maintenance.CheckpointAsync();

        Assert.Equal(MaintenanceStatus.Busy, checkpoint.Status);
    }
}
