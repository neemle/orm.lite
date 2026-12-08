using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Maintenance;

// D15.1 capabilities and D15.2 step 2: an unsupported operation is refused before any connection opens.
public sealed class MaintenanceCapabilityGateTests
{
    [Fact(DisplayName = "a provider declaring the operation's capability None is refused by name, with no gate," +
        " open or command")]
    public async Task Declared_none_is_refused()
    {
        var capability = Capability.Checkpoint;
        var rig = Rig.Of(j => new ScriptedProvider(j) { Capabilities = TestCapabilities.All(Support.Native).With(capability,
            Support.None) });

        var refused = await Assert.ThrowsAsync<CapabilityNotSupportedException>(() =>
            rig.Maintenance.CheckpointAsync());

        Assert.Equal(capability, refused.Capability);
        Assert.Equal("scripted", refused.Provider);
        Assert.Equal("CheckpointAsync", refused.Node);
        Assert.Empty(rig.Journal.Entries);
        Assert.Empty(rig.Sink.Statements);
    }

    [Fact(DisplayName = "a provider without the maintenance port is refused by the operation's capability, with no" +
        " open")]
    public async Task Portless_is_refused()
    {
        var rig = Rig.Portless();

        var refused = await Assert.ThrowsAsync<CapabilityNotSupportedException>(() =>
            rig.Maintenance.CheckpointAsync());

        Assert.Equal(Capability.Checkpoint, refused.Capability);
        Assert.Equal("portless", refused.Provider);
        Assert.Empty(rig.Ops.Connections);
        Assert.Empty(rig.Journal.Entries);
    }

    [Fact(DisplayName = "an Emulated capability counts as supported: only None is refused")]
    public async Task Emulated_runs()
    {
        var capability = Capability.Checkpoint;
        var rig = Rig.Of(j => new ScriptedProvider(j) { Capabilities = TestCapabilities.All(Support.Native).With(capability,
            Support.Emulated) });

        await rig.Maintenance.CheckpointAsync();

        Assert.Single(rig.Executed);
    }

    [Fact(DisplayName = "an operation that writes takes the writer gate exactly once, before the open, and releases" +
        " it last")]
    public async Task Writing_operations_take_the_gate()
    {
        var rig = Rig.Of();

        await rig.Maintenance.CheckpointAsync();

        Assert.Equal(["gate", "open:ops", "execute:checkpoint", "read", "close", "dispose-connection", "gate-release"],
            rig.Journal.Entries);
    }

    [Fact(DisplayName = "a gate that is a no-op (PostgreSQL) holds nothing and the call still runs")]
    public async Task No_op_gate()
    {
        var rig = Rig.Of(j => new ScriptedProvider(j) { GateIsNoOp = true });

        await rig.Maintenance.CheckpointAsync();

        Assert.Equal(["gate", "open:ops", "execute:checkpoint", "read", "close", "dispose-connection"],
            rig.Journal.Entries);
    }

    [Fact(DisplayName = "the command runs on its own connection from the Ops lane, outside any transaction, and the" +
        " caller's lane is left as it was")]
    public async Task Ops_lane_without_transaction()
    {
        var rig = Rig.Of();
        using var lane = DbLane.Enter(DbLaneKind.Request);

        await rig.Maintenance.CheckpointAsync();

        Assert.Single(rig.Ops.Connections);
        Assert.Empty(rig.Request.Connections);
        Assert.Empty(rig.Background.Connections);
        Assert.Equal(0, rig.Journal.Count("begin"));
        Assert.Null(rig.Ops.Commands[0].Transaction);
        Assert.Equal(DbLaneKind.Request, DbLane.Current);
    }

    [Fact(DisplayName = "the context hands out one maintenance instance")]
    public void One_instance()
    {
        var rig = Rig.Of();

        Assert.Same(rig.Context.Maintenance, rig.Context.Maintenance);
    }
}
