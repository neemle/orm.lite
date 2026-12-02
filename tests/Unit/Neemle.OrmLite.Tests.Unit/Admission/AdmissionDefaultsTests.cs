using System.Data.Common;
using Neemle.OrmLite.Tests.Unit.Exclusive;

namespace Neemle.OrmLite.Tests.Unit.Admission;

// ORML-142 S09 (AC-142-10 a-e and the sharing rule of ADR D12) on a stub factory that states the pools' default limits, so
// no engine is needed: the limit belongs to the pool. Lanes that hand one data source share one limit (the read replica),
// so do two contexts handed the same source, a database that is one resource has one limit for every lane and context, a
// lane's own setting replaces the default for that lane only, and a pool the factory says nothing about is not limited.
public sealed class AdmissionDefaultsTests
{
    private static RigDefaults Each(int? limit, GateSource? replica = null, bool perDatabase = false,
        Func<DbDataSource, int?>? state = null) =>
        new() { DefaultMaxActive = state ?? (_ => limit), PerDatabase = perDatabase, Replica = replica };

    private static GateSource Replica(string name = "replica") => new(name, new GateLog());

    private static IReadOnlyList<AdmissionFlows> Reads(GateRig rig, int each, out DbLaneScope request, out DbLaneScope background)
    {
        var reads = rig.Context.ForReads().DataSource;
        var requests = AdmissionFlows.Start(reads, DbLaneKind.Request, each, out request);
        var backgrounds = AdmissionFlows.Start(reads, DbLaneKind.Background, each, out background);
        return [requests, backgrounds];
    }

    private static async Task FinishAsync(params AdmissionFlows[] flows)
    {
        foreach (var f in flows) f.ReleaseAll();
        await Task.WhenAll(flows.SelectMany(f => f.Done)).Within();
    }

    [Fact(DisplayName = "(a) the three lanes of the read replica hand one pool: 10 Request plus 10 Background reads never hold more than the replica's limit of 2 in all")]
    public async Task The_replica_lanes_share_one_limit()
    {
        var replica = Replica();
        var rig = GateRig.Of(defaults: Each(null, replica, state: s => ReferenceEquals(s, replica) ? 2 : null));

        var flows = Reads(rig, 10, out var request, out var background);
        using var _ = request;
        using var __ = background;

        Assert.Equal(2, request.HeldLeases + background.HeldLeases);
        Assert.Equal(2, replica.Opens);
        Assert.Equal(2, replica.PeakOpen);
        await FinishAsync([.. flows]);
        Assert.Equal(2, replica.PeakOpen);
        Assert.Equal(20, replica.Opens);
    }

    [Fact(DisplayName = "(b) a pool whose default is null is not limited, and a lane's own limit still applies")]
    public async Task A_null_default_is_unlimited_and_an_explicit_limit_applies()
    {
        var rig = GateRig.Of(options: o => o.Admission.Request.MaxActive = 2, defaults: Each(null));

        var requests = AdmissionFlows.Start(rig, DbLaneKind.Request, 5, out var requestScope);
        using var _ = requestScope;
        var backgrounds = AdmissionFlows.Start(rig, DbLaneKind.Background, 5, out var backgroundScope);
        using var __ = backgroundScope;

        Assert.Equal(2, requestScope.HeldLeases);
        Assert.Equal(5, backgroundScope.HeldLeases);
        await FinishAsync(requests, backgrounds);
    }

    [Fact(DisplayName = "(d) a provider whose factory states no default is not limited until MaxActive is set")]
    public async Task A_factory_without_a_default_is_unlimited()
    {
        var rig = GateRig.Of();

        var flows = AdmissionFlows.Start(rig, DbLaneKind.Request, 50, out var scope);
        using var _ = scope;

        Assert.Equal(50, scope.HeldLeases);
        await FinishAsync(flows);
    }

    [Fact(DisplayName = "(e) the Request and Background lanes of a primary context are separate pools, each with the limit of its own pool")]
    public async Task Separate_primary_pools_keep_separate_limits()
    {
        var rig = GateRig.Of(defaults: Each(2));

        var requests = AdmissionFlows.Start(rig, DbLaneKind.Request, 5, out var requestScope);
        using var _ = requestScope;
        var backgrounds = AdmissionFlows.Start(rig, DbLaneKind.Background, 5, out var backgroundScope);
        using var __ = backgroundScope;

        Assert.Equal(2, requestScope.HeldLeases);
        Assert.Equal(2, backgroundScope.HeldLeases);
        await FinishAsync(requests, backgrounds);
    }

    [Fact(DisplayName = "a lane's own limit replaces the pool's default for that lane only")]
    public async Task An_explicit_limit_replaces_the_default_for_its_lane_only()
    {
        var rig = GateRig.Of(options: o => o.Admission.Request.MaxActive = 1, defaults: Each(3));

        var requests = AdmissionFlows.Start(rig, DbLaneKind.Request, 5, out var requestScope);
        using var _ = requestScope;
        var backgrounds = AdmissionFlows.Start(rig, DbLaneKind.Background, 5, out var backgroundScope);
        using var __ = backgroundScope;

        Assert.Equal(1, requestScope.HeldLeases);
        Assert.Equal(3, backgroundScope.HeldLeases);
        await FinishAsync(requests, backgrounds);
    }

    [Fact(DisplayName = "(c) a database that is one resource has one limit for every lane and every context that names it")]
    public async Task One_database_has_one_slot_for_all_lanes_and_contexts()
    {
        var key = GateRig.NewKey();
        var first = GateRig.Of(key, defaults: Each(1, perDatabase: true));
        var second = GateRig.Of(key, defaults: Each(1, perDatabase: true));
        var other = GateRig.Of(defaults: Each(1, perDatabase: true));

        var holder = AdmissionFlows.Start(first, DbLaneKind.Request, 1, out var holderScope);
        using var _ = holderScope;
        var sameLane = AdmissionFlows.Start(first, DbLaneKind.Background, 1, out var backgroundScope);
        using var __ = backgroundScope;
        var sameDatabase = AdmissionFlows.Start(second, DbLaneKind.Request, 1, out var secondScope);
        using var ___ = secondScope;
        var elsewhere = AdmissionFlows.Start(other, DbLaneKind.Request, 1, out var otherScope);
        using var ____ = otherScope;

        Assert.Equal([0], holder.Order);
        Assert.Empty(sameLane.Order);
        Assert.Empty(sameDatabase.Order);
        Assert.Equal([0], elsewhere.Order);
        holder.ReleaseAll();
        await holder.Done[0].Within();
        await sameLane.Admitted(0).Within();
        Assert.Empty(sameDatabase.Order);
        await FinishAsync(sameLane);
        await sameDatabase.Admitted(0).Within();
        await FinishAsync(sameDatabase, elsewhere);
    }

    [Fact(DisplayName = "(c) a database with no key has a slot private to its context: its lanes share it and another private database is not delayed")]
    public async Task A_private_database_has_a_private_slot()
    {
        var first = GateRig.Of(null, defaults: Each(1, perDatabase: true));
        var second = GateRig.Of(null, defaults: Each(1, perDatabase: true));

        var holder = AdmissionFlows.Start(first, DbLaneKind.Request, 1, out var holderScope);
        using var _ = holderScope;
        var sameContext = AdmissionFlows.Start(first, DbLaneKind.Background, 1, out var backgroundScope);
        using var __ = backgroundScope;
        var elsewhere = AdmissionFlows.Start(second, DbLaneKind.Request, 1, out var otherScope);
        using var ___ = otherScope;

        Assert.Equal([0], holder.Order);
        Assert.Empty(sameContext.Order);
        Assert.Equal([0], elsewhere.Order);
        holder.ReleaseAll();
        await sameContext.Admitted(0).Within();
        await FinishAsync(holder, sameContext, elsewhere);
    }

    [Fact(DisplayName = "two contexts of one database handed the same pool share its limit: 10 reads through each never hold more than 2 in all")]
    public async Task Two_contexts_on_one_source_share_one_limit()
    {
        var replica = Replica();
        var key = GateRig.NewKey();
        var one = GateRig.Of(key, defaults: Each(null, replica, state: s => ReferenceEquals(s, replica) ? 2 : null));
        var two = GateRig.Of(key, defaults: Each(null, replica, state: s => ReferenceEquals(s, replica) ? 2 : null));

        var a = AdmissionFlows.Start(one.Context.ForReads().DataSource, DbLaneKind.Request, 10, out var scopeA);
        using var _ = scopeA;
        var b = AdmissionFlows.Start(two.Context.ForReads().DataSource, DbLaneKind.Request, 10, out var scopeB);
        using var __ = scopeB;

        Assert.Equal(2, replica.PeakOpen);
        Assert.Equal(2, scopeA.HeldLeases + scopeB.HeldLeases);
        await FinishAsync(a, b);
        Assert.Equal(2, replica.PeakOpen);
        Assert.Equal(20, replica.Opens);
    }

    [Fact(DisplayName = "two contexts of one database handed two different pools keep two limits")]
    public async Task Two_pools_keep_two_limits()
    {
        var one = Replica("replica-one");
        var other = Replica("replica-two");
        var key = GateRig.NewKey();
        var first = GateRig.Of(key, defaults: Each(null, one, state: s => ReferenceEquals(s, one) ? 2 : null));
        var second = GateRig.Of(key, defaults: Each(null, other, state: s => ReferenceEquals(s, other) ? 2 : null));

        var a = AdmissionFlows.Start(first.Context.ForReads().DataSource, DbLaneKind.Request, 6, out var scopeA);
        using var _ = scopeA;
        var b = AdmissionFlows.Start(second.Context.ForReads().DataSource, DbLaneKind.Request, 6, out var scopeB);
        using var __ = scopeB;

        Assert.Equal(2, scopeA.HeldLeases);
        Assert.Equal(2, scopeB.HeldLeases);
        await FinishAsync(a, b);
    }

    [Fact(DisplayName = "a provider with no database key has one gate per context, so one pool shared by two such contexts gets one limit per context (the documented residual)")]
    public async Task A_keyless_database_gives_one_limit_per_context()
    {
        var replica = Replica();
        var first = GateRig.Of(null, defaults: Each(null, replica, state: s => ReferenceEquals(s, replica) ? 2 : null));
        var second = GateRig.Of(null, defaults: Each(null, replica, state: s => ReferenceEquals(s, replica) ? 2 : null));

        var a = AdmissionFlows.Start(first.Context.ForReads().DataSource, DbLaneKind.Request, 6, out var scopeA);
        using var _ = scopeA;
        var b = AdmissionFlows.Start(second.Context.ForReads().DataSource, DbLaneKind.Request, 6, out var scopeB);
        using var __ = scopeB;

        Assert.Equal(2, scopeA.HeldLeases);
        Assert.Equal(2, scopeB.HeldLeases);
        Assert.Equal(4, replica.PeakOpen);
        await FinishAsync(a, b);
    }

    [Fact(DisplayName = "the pool's default is asked once per lane when the context opens, never per lease")]
    public async Task The_default_is_read_once_per_lane()
    {
        var asked = 0;
        var rig = GateRig.Of(defaults: Each(null, state: _ =>
        {
            Interlocked.Increment(ref asked);
            return 3;
        }));
        var atOpen = Volatile.Read(ref asked);

        var flows = AdmissionFlows.Start(rig, DbLaneKind.Request, 20, out var scope);
        using var _ = scope;
        var more = AdmissionFlows.Start(rig, DbLaneKind.Background, 20, out var backgroundScope);
        using var __ = backgroundScope;
        await FinishAsync(flows, more);

        Assert.Equal(2, atOpen);
        Assert.Equal(atOpen, Volatile.Read(ref asked));
    }

    [Theory(DisplayName = "a default below 1 is refused when the context opens, naming the provider")]
    [InlineData(0)]
    [InlineData(-4)]
    public void A_default_below_one_is_refused(int stated)
    {
        var refused = Assert.Throws<InvalidOperationException>(() => GateRig.Of(defaults: Each(stated)));

        Assert.Contains(stated.ToString(System.Globalization.CultureInfo.InvariantCulture), refused.Message, StringComparison.Ordinal);
        Assert.Contains("admission limit", refused.Message, StringComparison.Ordinal);
    }
}
