using System.Data.Common;

namespace Neemle.OrmLite.Tests.Unit.Exclusive;

// AC-141-02/03/04 at the unit tier: the database gate every leased connection passes, driven through the public surface
// (an ordinary open, AcquireExclusiveAsync, and a provider's DatabaseKeyOf) over doubles. A call that has to wait does
// its waiting before its task is returned, so "the task is not complete" is the deterministic signal that it waits.
public sealed class DatabaseGateTests
{
    [Fact(DisplayName = "connections are shared: with no acquirer any number open at once, each at once")]
    public async Task Leases_are_shared()
    {
        var rig = GateRig.Of();

        var first = rig.DataSource.OpenConnectionAsync();
        var second = rig.DataSource.OpenConnectionAsync();

        Assert.True(first.IsCompleted);
        Assert.True(second.IsCompleted);
        await (await first).DisposeAsync();
        await (await second).DisposeAsync();
    }

    [Fact(DisplayName = "an acquisition waits for every connection in use and is granted when the last one closes")]
    public async Task Acquisition_drains()
    {
        var rig = GateRig.Of();
        var first = await rig.OpenAsync();
        var second = await rig.OpenAsync();

        var acquire = rig.Maintenance.AcquireExclusiveAsync();

        Assert.False(acquire.IsCompleted);
        await first.DisposeAsync();
        Assert.False(acquire.IsCompleted);
        await second.DisposeAsync();
        await using var scope = await acquire.Within();
    }

    [Fact(DisplayName = "a call that comes after the acquisition began waits without opening a connection, and goes on" +
        " only once the scope is disposed")]
    public async Task Later_callers_wait_for_dispose()
    {
        var rig = GateRig.Of();
        var held = await rig.OpenAsync();
        var acquire = rig.Maintenance.AcquireExclusiveAsync();
        var opens = rig.Background.Opens;

        var late = rig.DataSource.OpenConnectionAsync();

        Assert.False(late.IsCompleted);
        Assert.Equal(opens, rig.Background.Opens);
        var waiting = late.AsTask();
        await held.DisposeAsync();
        var scope = await acquire.Within();
        await Wait.StaysPending(waiting);
        await scope.DisposeAsync();
        await using var connection = await waiting.Within();
        Assert.Equal(opens + 1, rig.Background.Opens);
    }

    [Fact(DisplayName = "a caller waiting at the raised gate whose token is cancelled throws OperationCanceledException" +
        " and leaves nothing behind")]
    public async Task Cancelled_waiter_leaves_nothing()
    {
        var rig = GateRig.Of();
        await using var scope = await rig.Maintenance.AcquireExclusiveAsync().Within();
        using var cancellation = new CancellationTokenSource();
        var late = rig.DataSource.OpenConnectionAsync(cancellation.Token).AsTask();
        Assert.False(late.IsCompleted);

        await cancellation.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => late.Within());
        Assert.Equal(0, rig.Background.Opens);
        await scope.DisposeAsync();
        Assert.True(rig.Maintenance.AcquireExclusiveAsync().IsCompleted);
    }

    [Fact(DisplayName = "cancelling an acquisition that is still draining lowers the gate, so the callers it held back" +
        " go on")]
    public async Task Cancelled_acquirer_lowers_the_gate()
    {
        var rig = GateRig.Of();
        var held = await rig.OpenAsync();
        using var cancellation = new CancellationTokenSource();
        var acquire = rig.Maintenance.AcquireExclusiveAsync(ct: cancellation.Token);
        var late = rig.DataSource.OpenConnectionAsync().AsTask();
        Assert.False(acquire.IsCompleted);
        Assert.False(late.IsCompleted);

        await cancellation.CancelAsync();

        var cancelled = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => acquire.Within());
        Assert.True(cancelled.CancellationToken.IsCancellationRequested);
        await using var resumed = await late.Within();
        await held.DisposeAsync();
        await resumed.DisposeAsync();
        await using var next = await rig.Maintenance.AcquireExclusiveAsync().Within();
    }

    [Fact(DisplayName = "two acquirers of one database are served one at a time, and the second holds nothing while it" +
        " waits")]
    public async Task Acquirers_are_serialized()
    {
        var first = GateRig.Of();
        var second = first.Second();
        var scope = await first.Maintenance.AcquireExclusiveAsync().Within();

        var waiting = second.Maintenance.AcquireExclusiveAsync();

        Assert.False(waiting.IsCompleted);
        Assert.Equal(0, second.Opens);
        await scope.DisposeAsync();
        await using var granted = await waiting.Within();
    }

    [Fact(DisplayName = "a second acquirer given a timeout throws TimeoutException while the first holds, and a retry is" +
        " granted once the first is disposed")]
    public async Task Second_acquirer_times_out()
    {
        var first = GateRig.Of();
        var second = first.Second();
        var scope = await first.Maintenance.AcquireExclusiveAsync().Within();
        var request = new ExclusiveRequest { Timeout = TimeSpan.FromMilliseconds(200) };

        var timeout = await Assert.ThrowsAsync<TimeoutException>(() => second.Maintenance.AcquireExclusiveAsync(request));

        Assert.Null(timeout.InnerException);
        Assert.DoesNotContain("secret", timeout.Message, StringComparison.Ordinal);
        Assert.Equal(0, second.Opens);
        await scope.DisposeAsync();
        await using var retry = await second.Maintenance.AcquireExclusiveAsync(request).Within();
    }

    [Fact(DisplayName = "two contexts on one database share the gate: while one holds the scope the other's ordinary" +
        " open waits until it is disposed")]
    public async Task Second_context_waits()
    {
        var holder = GateRig.Of();
        var other = holder.Second();
        var scope = await holder.Maintenance.AcquireExclusiveAsync().Within();

        var open = other.DataSource.OpenConnectionAsync();

        Assert.False(open.IsCompleted);
        Assert.Equal(0, other.Opens);
        await scope.DisposeAsync();
        await using var connection = await open.AsTask().Within();
    }

    [Fact(DisplayName = "databases with different keys are independent: neither an open nor an acquisition of the other" +
        " waits for a scope held on one")]
    public async Task Unrelated_databases_continue()
    {
        var held = GateRig.Of();
        var unrelated = GateRig.Of();
        await using var scope = await held.Maintenance.AcquireExclusiveAsync().Within();

        var open = unrelated.DataSource.OpenConnectionAsync();

        Assert.True(open.IsCompleted);
        await (await open).DisposeAsync();
        var acquire = unrelated.Maintenance.AcquireExclusiveAsync();
        Assert.True(acquire.IsCompleted);
        await (await acquire).DisposeAsync();
    }

    [Fact(DisplayName = "a provider that names no database key gives each data source a gate of its own that excludes" +
        " nobody else")]
    public async Task Null_key_is_private()
    {
        var one = GateRig.Of(key: null);
        var other = GateRig.Of(key: null);
        await using var scope = await one.Maintenance.AcquireExclusiveAsync().Within();

        var open = other.DataSource.OpenConnectionAsync();

        Assert.True(open.IsCompleted);
        await (await open).DisposeAsync();
        var acquire = other.Maintenance.AcquireExclusiveAsync();
        Assert.True(acquire.IsCompleted);
        await (await acquire).DisposeAsync();
    }

    [Fact(DisplayName = "a null key is private to one data source, but that data source's own lanes meet in its gate")]
    public async Task Null_key_gates_its_own_lanes()
    {
        var rig = GateRig.Of(key: null);
        await using var scope = await rig.Maintenance.AcquireExclusiveAsync().Within();

        var open = rig.DataSource.OpenConnectionAsync();

        Assert.False(open.IsCompleted);
        await scope.DisposeAsync();
        await (await open).DisposeAsync();
    }

    [Fact(DisplayName = "a connection reported closed twice counts once: the drain still waits for the other connection")]
    public async Task Ticket_released_twice_counts_once()
    {
        var rig = GateRig.Of();
        var closedTwice = await rig.OpenAsync();
        var stillOpen = await rig.OpenAsync();
        var acquire = rig.Maintenance.AcquireExclusiveAsync();

        await closedTwice.DisposeAsync();
        ((GateConnection)closedTwice).RaiseClosed();

        await Wait.StaysPending(acquire);
        await stillOpen.DisposeAsync();
        await using var scope = await acquire.Within();
    }

    [Fact(DisplayName = "the gate is entered once per connection whatever lane it uses: a request-lane open waits too")]
    public async Task Every_lane_waits()
    {
        var rig = GateRig.Of();
        await using var scope = await rig.Maintenance.AcquireExclusiveAsync().Within();
        using var lane = DbLane.Enter(DbLaneKind.Request);

        var open = rig.DataSource.OpenConnectionAsync();

        Assert.False(open.IsCompleted);
        Assert.Equal(0, rig.Request.Opens);
        await scope.DisposeAsync();
        await (await open).DisposeAsync();
        Assert.Equal(1, rig.Request.Opens);
    }

    private sealed class KeyedProvider(string id, string key) : ISqlProvider, IMaintenanceProvider
    {
        public string Id => id;

        public CapabilitySet Capabilities => TestCapabilities.All(Support.Native);

        public ISerializer CreateSerializer() => Postgres.PostgresProvider.Instance.CreateSerializer();

        public string? DatabaseKeyOf(DbDataSource source) => key;

        public string? RenderExclusiveEnter() => null;

        public string? RenderExclusiveExit() => null;
    }

    private static OrmContext KeyedContext(string id, string key)
    {
        var rig = GateRig.Of();
        var provider = new KeyedProvider(id, key);
        return new OrmContext(new GatedDataSource(provider, rig.Request, rig.Background, rig.Ops), provider);
    }

    [Fact(DisplayName = "two providers of different ids that name one database key get different gates (an open of the other waits for " +
        "nothing), while one provider id with one key shares one gate (the registry key carries the provider id)")]
    public async Task Gates_are_namespaced_by_the_provider_id()
    {
        var key = GateRig.NewKey();
        var holder = KeyedContext("provider-a", key);
        var other = KeyedContext("provider-b", key);
        var same = KeyedContext("provider-a", key);

        await using var scope = await holder.Maintenance.AcquireExclusiveAsync().Within();

        var open = other.DataSource.OpenConnectionAsync();
        Assert.True(open.IsCompletedSuccessfully, "a provider of another id met this gate");
        await (await open).DisposeAsync();
        var waiting = same.DataSource.OpenConnectionAsync();
        Assert.False(waiting.IsCompleted);
        await scope.DisposeAsync();
        await (await waiting.AsTask().Within()).DisposeAsync();
    }
}
