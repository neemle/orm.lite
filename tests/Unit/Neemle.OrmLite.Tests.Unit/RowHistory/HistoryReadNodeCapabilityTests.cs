using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Sql;

namespace Neemle.OrmLite.Tests.Unit.RowHistory;

public sealed class HistoryReadNodeCapabilityTests
{
    private const string Trigger = "Trigger";

    private static readonly HistoryStateQuery State = new(
        "t", "id", null, NodeList.Empty, NodeList.Empty, new Param(0, "t"), new Param(1, Guid.Empty), new Param(2, 1L), null);

    private static Node[] ReadNodes() =>
    [
        new HistoryChangedKeys(new Param(0, "{}")),
        State,
        new HistoryRevertUpdate(State, "deleted_at", NodeList.Empty, null),
        new HistorySoftDeleteLookup(new Param(0, new[] { "t" }), new Param(1, new[] { Guid.Empty })),
    ];

    private sealed class WithoutJsonDocument : ISqlProvider
    {
        public string Id => "synthetic";

        public CapabilitySet Capabilities { get; } = CapabilitySet.Declare(
            [.. Enum.GetValues<Capability>().Select(c => (c, c == Capability.JsonDocument ? Support.None : Support.Native))]);

        public ISerializer CreateSerializer() => new FixtureSerializer();
    }

    [Fact(DisplayName = "ORML-175 AC4 the four history read nodes require JsonDocument and nothing else")]
    public void The_read_nodes_require_json_document() =>
        Assert.All(ReadNodes(), node => Assert.Equal([Capability.JsonDocument], node.Requires()));

    [Fact(DisplayName = "ORML-175 AC4 the history function and the history install stay Trigger-only: RowHistoryTriggers, and ObjectMarker for the install")]
    public void The_install_nodes_keep_their_requirements()
    {
        Assert.Equal([Capability.RowHistoryTriggers], new RowHistoryFunction("app.actor").Requires());
        Assert.Equal(
            [Capability.RowHistoryTriggers, Capability.ObjectMarker],
            new RowHistoryInstall("app.actor", NodeList.Empty).Requires());
    }

    [Fact(DisplayName = "ORML-175 F1 a provider that declares RowHistoryTriggers and ObjectMarker but not JsonDocument is refused at the first history read, naming JsonDocument")]
    public void A_provider_without_json_document_fails_on_the_first_history_read()
    {
        var provider = new WithoutJsonDocument();

        Assert.All(ReadNodes(), node =>
        {
            var refusal = Assert.Throws<CapabilityNotSupportedException>(
                () => StatementCompiler.Compile(node, provider, StatementKind.Read, "t"));
            Assert.Equal(Capability.JsonDocument, refusal.Capability);
            Assert.Equal("synthetic", refusal.Provider);
        });
    }

    [Fact(DisplayName = "ORML-175 F1 the same provider's manifest builds a Trigger soft entity with no ORMLITE015, so the build admits what the history read refuses")]
    public void The_build_admits_the_trigger_entity_of_that_provider()
    {
        var run = HistoryGeneratorRun.Run(
            HistoryGeneratorRun.Entity(), null, "synthetic",
            ("synthetic", HistoryGeneratorRun.Manifest("JsonDocument")));

        Assert.Equal(0, run.Count("ORMLITE015"));
        Assert.Equal(0, run.Count("ORMLITE019"));
        Assert.Equal(Trigger, run.Resolved().Single().Mode);
    }
}
