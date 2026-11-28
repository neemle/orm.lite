using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Maintenance;

// D15.2: ct and the timeout go to the driver; every exception propagates as the same instance and everything is released.
public sealed class MaintenancePassThroughTests
{
    public static TheoryData<string> Operations() => Fixtures.OperationNames();

    [Theory(DisplayName = "the caller's token reaches the gate, the open, the command and the provider's read")]
    [InlineData("CheckpointAsync")]
    [InlineData("CheckIntegrityAsync")]
    public async Task Token_passes_through(string operation)
    {
        var rig = Rig.Of();
        using var cts = new CancellationTokenSource();

        await Fixtures.Call(operation)(rig.Maintenance, cts.Token);

        if (operation == "CheckpointAsync") Assert.Equal(cts.Token, rig.Scripted.GateToken);
        Assert.Equal(cts.Token, rig.Ops.Connections[0].OpenToken);
        Assert.Equal(cts.Token, rig.Ops.Commands[0].ExecuteToken);
        Assert.Equal(cts.Token, rig.Scripted.ReadToken);
    }

    [Theory(DisplayName = "the request's timeout is set as CommandTimeout on every command, rounded up to whole seconds")]
    [InlineData("CheckpointAsync")]
    [InlineData("VacuumAsync")]
    [InlineData("AnalyzeAsync")]
    [InlineData("ReindexAsync")]
    [InlineData("CheckIntegrityAsync")]
    public async Task Timeout_is_the_command_timeout(string operation)
    {
        var rig = Rig.Of(j => new ScriptedProvider(j) { CheckpointsBeforeVacuum = true });
        var timeout = TimeSpan.FromMilliseconds(1200);

        await (operation switch
        {
            "CheckpointAsync" => rig.Maintenance.CheckpointAsync(new CheckpointRequest { Timeout = timeout }),
            "VacuumAsync" => rig.Maintenance.VacuumAsync(new VacuumRequest { Timeout = timeout }),
            "AnalyzeAsync" => rig.Maintenance.AnalyzeAsync(new AnalyzeRequest { Timeout = timeout }),
            "ReindexAsync" => rig.Maintenance.ReindexAsync(new ReindexRequest { Timeout = timeout }),
            _ => rig.Maintenance.CheckIntegrityAsync(new IntegrityCheckRequest { Timeout = timeout }),
        });

        Assert.NotEmpty(rig.Ops.Commands);
        Assert.All(rig.Ops.Commands, c => Assert.Equal(2, c.CommandTimeout));
    }

    [Theory(DisplayName = "without a timeout CommandTimeout is left to the driver")]
    [MemberData(nameof(Operations))]
    public async Task No_timeout_keeps_the_driver_default(string operation)
    {
        var rig = Rig.Of();

        await Fixtures.Call(operation)(rig.Maintenance, default);

        Assert.All(rig.Ops.Commands, c => Assert.False(c.TimeoutSet));
    }

    [Theory(DisplayName = "a token already cancelled throws OperationCanceledException with no gate, open or command")]
    [MemberData(nameof(Operations))]
    public async Task Pre_cancelled(string operation)
    {
        var rig = Rig.Of();
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        var thrown = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Fixtures.Call(operation)(rig.Maintenance, cts.Token));

        Assert.Equal(cts.Token, thrown.CancellationToken);
        Assert.Empty(rig.Journal.Entries);
    }

    [Fact(DisplayName = "an exception from the gate propagates as the same instance, and nothing is opened")]
    public async Task Gate_failure()
    {
        var failure = new TimeoutException("gate");
        var rig = Rig.Of(j => new ScriptedProvider(j) { GateFailure = failure });

        var thrown = await Assert.ThrowsAsync<TimeoutException>(() => rig.Maintenance.VacuumAsync());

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

    [Theory(DisplayName = "an exception from the command propagates as the same instance after one execute, and everything is released")]
    [InlineData("CheckpointAsync", true)]
    [InlineData("CheckIntegrityAsync", false)]
    public async Task Execute_failure(string operation, bool gated)
    {
        var failure = new InvalidOperationException("execute");
        var rig = Rig.Of();
        rig.Ops.ExecuteFailure = failure;

        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(() => Fixtures.Call(operation)(rig.Maintenance, default));

        Assert.Same(failure, thrown);
        Assert.Single(rig.Executed);
        Assert.True(rig.Ops.Commands[0].IsDisposed);
        Assert.True(rig.Ops.Connections[0].IsDisposed);
        Assert.Equal(gated ? 1 : 0, rig.Journal.Count("gate-release"));
        Assert.Equal(rig.Journal.Count("gate"), rig.Journal.Count("gate-release"));
    }

    [Theory(DisplayName = "an exception from the provider's read propagates as the same instance, and the reader, command, connection and gate are released")]
    [InlineData("CheckpointAsync")]
    [InlineData("CheckIntegrityAsync")]
    public async Task Read_failure(string operation)
    {
        var failure = new MaintenanceUnexpectedResponseException(MaintenanceOperation.Checkpoint, "scripted");
        var rig = Rig.Of(j => new ScriptedProvider(j) { ReadFailure = failure });

        var thrown = await Assert.ThrowsAsync<MaintenanceUnexpectedResponseException>(() => Fixtures.Call(operation)(rig.Maintenance, default));

        Assert.Same(failure, thrown);
        Assert.Single(rig.Executed);
        Assert.True(rig.Ops.Commands[0].Reader!.IsClosed);
        Assert.True(rig.Ops.Commands[0].IsDisposed);
        Assert.True(rig.Ops.Connections[0].IsDisposed);
        Assert.Equal(rig.Journal.Count("gate"), rig.Journal.Count("gate-release"));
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

    [Fact(DisplayName = "the provider's answer is the result: Busy from the checkpoint, the integrity result as read")]
    public async Task Answer_is_the_result()
    {
        var findings = new IntegrityCheckResult(MaintenanceStatus.IssuesFound, [new IntegrityFinding("bad page")], true);
        var rig = Rig.Of(j => new ScriptedProvider(j) { Integrity = findings });
        rig.Scripted.Checkpoints.Enqueue(MaintenanceStatus.Busy);

        var checkpoint = await rig.Maintenance.CheckpointAsync();
        var integrity = await rig.Maintenance.CheckIntegrityAsync();

        Assert.Equal(MaintenanceStatus.Busy, checkpoint.Status);
        Assert.Same(findings, integrity);
    }
}
