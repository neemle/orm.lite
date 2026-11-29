using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Maintenance;

// D15.1 capabilities and D15.2 step 2: an unsupported operation is refused before any connection opens.
public sealed class MaintenanceCapabilityGateTests
{
    private static readonly Dictionary<string, Capability> CapabilityOf = new()
    {
        ["CheckpointAsync"] = Capability.Checkpoint,
        ["VacuumAsync"] = Capability.Vacuum,
        ["AnalyzeAsync"] = Capability.Analyze,
        ["ReindexAsync"] = Capability.Reindex,
        ["CheckIntegrityAsync"] = Capability.IntegrityCheck,
    };

    public static TheoryData<string> Operations() => Fixtures.OperationNames();

    [Theory(DisplayName = "a provider declaring the operation's capability None is refused by name, with no gate, open or command")]
    [MemberData(nameof(Operations))]
    public async Task Declared_none_is_refused(string operation)
    {
        var capability = CapabilityOf[operation];
        var rig = Rig.Of(j => new ScriptedProvider(j) { Capabilities = CapabilitySet.Everything().With(capability, Support.None) });

        var refused = await Assert.ThrowsAsync<CapabilityNotSupportedException>(() => Fixtures.Call(operation)(rig.Maintenance, default));

        Assert.Equal(capability, refused.Capability);
        Assert.Equal("scripted", refused.Provider);
        Assert.Equal(operation, refused.Node);
        Assert.Empty(rig.Journal.Entries);
        Assert.Empty(rig.Sink.Statements);
    }

    [Theory(DisplayName = "a provider without the maintenance port is refused by the operation's capability, with no open")]
    [MemberData(nameof(Operations))]
    public async Task Portless_is_refused(string operation)
    {
        var rig = Rig.Portless();

        var refused = await Assert.ThrowsAsync<CapabilityNotSupportedException>(() => Fixtures.Call(operation)(rig.Maintenance, default));

        Assert.Equal(CapabilityOf[operation], refused.Capability);
        Assert.Equal("portless", refused.Provider);
        Assert.Empty(rig.Ops.Connections);
        Assert.Empty(rig.Journal.Entries);
    }

    [Theory(DisplayName = "an Emulated capability counts as supported: only None is refused")]
    [MemberData(nameof(Operations))]
    public async Task Emulated_runs(string operation)
    {
        var capability = CapabilityOf[operation];
        var rig = Rig.Of(j => new ScriptedProvider(j) { Capabilities = CapabilitySet.Everything().With(capability, Support.Emulated) });

        await Fixtures.Call(operation)(rig.Maintenance, default);

        Assert.Single(rig.Executed);
    }

    [Theory(DisplayName = "an operation that writes takes the writer gate exactly once, before the open, and releases it last")]
    [InlineData("CheckpointAsync", "checkpoint", true)]
    [InlineData("VacuumAsync", "vacuum", false)]
    [InlineData("AnalyzeAsync", "analyze *", false)]
    [InlineData("ReindexAsync", "reindex *", false)]
    public async Task Writing_operations_take_the_gate(string operation, string text, bool reads)
    {
        var rig = Rig.Of();

        await Fixtures.Call(operation)(rig.Maintenance, default);

        string[] expected = reads
            ? ["gate", "open:ops", "execute:" + text, "read", "close", "dispose-connection", "gate-release"]
            : ["gate", "open:ops", "execute:" + text, "close", "dispose-connection", "gate-release"];
        Assert.Equal(expected, rig.Journal.Entries);
    }

    [Fact(DisplayName = "the integrity check reads only: it never takes the writer gate")]
    public async Task Integrity_takes_no_gate()
    {
        var rig = Rig.Of();

        await rig.Maintenance.CheckIntegrityAsync();

        Assert.Equal(["open:ops", "execute:integrity 100", "read", "close", "dispose-connection"], rig.Journal.Entries);
    }

    [Fact(DisplayName = "a gate that is a no-op (PostgreSQL) holds nothing and the call still runs")]
    public async Task No_op_gate()
    {
        var rig = Rig.Of(j => new ScriptedProvider(j) { GateIsNoOp = true });

        await rig.Maintenance.AnalyzeAsync();

        Assert.Equal(["gate", "open:ops", "execute:analyze *", "close", "dispose-connection"], rig.Journal.Entries);
    }

    [Fact(DisplayName = "the command runs on its own connection from the Ops lane, outside any transaction, and the caller's lane is left as it was")]
    public async Task Ops_lane_without_transaction()
    {
        var rig = Rig.Of();
        using var lane = DbLane.Enter(DbLaneKind.Request);

        await rig.Maintenance.ReindexAsync();

        Assert.Single(rig.Ops.Connections);
        Assert.Empty(rig.Request.Connections);
        Assert.Empty(rig.Background.Connections);
        Assert.Equal(0, rig.Journal.Count("begin"));
        Assert.Null(rig.Ops.Commands[0].Transaction);
        Assert.Equal(DbLaneKind.Request, DbLane.Current);
    }

    [Fact(DisplayName = "the request names the target: ANALYZE and REINDEX render the table or index given")]
    public async Task Targets_reach_the_provider()
    {
        var rig = Rig.Of();

        await rig.Maintenance.AnalyzeAsync(new AnalyzeRequest { Table = Fixtures.Table("notes") });
        await rig.Maintenance.ReindexAsync(new ReindexRequest { Table = Fixtures.Table("tags") });
        await rig.Maintenance.ReindexAsync(new ReindexRequest { Index = Fixtures.Index("ix_tags") });

        Assert.Equal(["execute:analyze notes", "execute:reindex tags", "execute:reindex ix_tags"], rig.Executed);
    }

    [Fact(DisplayName = "the context hands out one maintenance instance")]
    public void One_instance()
    {
        var rig = Rig.Of();

        Assert.Same(rig.Context.Maintenance, rig.Context.Maintenance);
    }
}
