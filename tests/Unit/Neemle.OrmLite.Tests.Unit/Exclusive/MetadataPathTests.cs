using Neemle.OrmLite.Nodes;
using Diff = global::Neemle.OrmLite.SchemaDiff;

namespace Neemle.OrmLite.Tests.Unit.Exclusive;

// AC-141-10, the third way a connection is leased: the schema-diff metadata open. It enters the gate before it opens,
// frees its ticket when the observation ends and when the open fails, wraps what a schema diff wraps, and still does not
// stamp the actor.
public sealed class MetadataPathTests
{
    private static SchemaDiffTarget Target()
    {
        var items = EntityDescriptor.Of("Eitems", "items", true)
            .Property("Id", "id", ColumnType.Int64, false, true)
            .Property("Note", "note", ColumnType.Text, true, false);
        return new(OrmSchema.Of("unit_gate", items), "unit-v1", new("unit-scope", "public", ["items"]),
            new(8, 40, 400, 20, 500));
    }

    [Fact(DisplayName = "an observation enters the gate before its metadata connection opens: while the gate is raised it" +
        " opens nothing, and it completes once the scope is disposed")]
    public async Task Observation_waits_at_the_raised_gate()
    {
        var rig = GateRig.Of();
        var scope = await rig.Maintenance.AcquireExclusiveAsync().Within();

        var observation = Diff.ObserveAsync(rig.Context, Target());

        Assert.False(observation.IsCompleted);
        Assert.Equal(0, rig.Background.Opens);
        await scope.DisposeAsync();
        Assert.NotNull(await observation.Within());
    }

    [Fact(DisplayName = "an observation frees its ticket when it ends, so an acquisition is granted at once")]
    public async Task Observation_frees_its_ticket()
    {
        var rig = GateRig.Of();

        await Diff.ObserveAsync(rig.Context, Target()).Within();

        var acquire = rig.Maintenance.AcquireExclusiveAsync();
        Assert.True(acquire.IsCompleted);
        await (await acquire).DisposeAsync();
    }

    [Fact(DisplayName = "an observation whose connection fails to open is a SchemaDiffException carrying the failure and" +
        " frees its ticket")]
    public async Task Failed_open_frees_the_ticket()
    {
        var rig = GateRig.Of();
        var failure = new IOException("open");
        rig.Background.OpenFailure = failure;

        var thrown = await Assert.ThrowsAsync<SchemaDiffException>(() => Diff.ObserveAsync(rig.Context, Target()));

        Assert.Same(failure, thrown.InnerException);
        rig.Background.OpenFailure = null;
        var acquire = rig.Maintenance.AcquireExclusiveAsync();
        Assert.True(acquire.IsCompleted);
        await (await acquire).DisposeAsync();
    }

    [Fact(DisplayName = "an observation cancelled while it waits at the raised gate is a SchemaDiffCanceledException and" +
        " leaves nothing behind")]
    public async Task Cancelled_at_the_gate()
    {
        var rig = GateRig.Of();
        var scope = await rig.Maintenance.AcquireExclusiveAsync().Within();
        using var cancellation = new CancellationTokenSource();
        var observation = Diff.ObserveAsync(rig.Context, Target(), cancellation.Token);
        Assert.False(observation.IsCompleted);

        await cancellation.CancelAsync();

        await Assert.ThrowsAsync<SchemaDiffCanceledException>(() => observation.Within());
        Assert.Equal(0, rig.Background.Opens);
        await scope.DisposeAsync();
        Assert.True(rig.Maintenance.AcquireExclusiveAsync().IsCompleted);
    }

    [Fact(DisplayName = "the metadata open stamps no actor, as it never did: a failing stamp does not fail an observation")]
    public async Task Metadata_open_does_not_stamp()
    {
        var rig = GateRig.Of();
        rig.Provider.StampFailure = new InvalidOperationException("stamp");

        Assert.NotNull(await Diff.ObserveAsync(rig.Context, Target()).Within());
    }
}
