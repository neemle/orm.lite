using System.Reflection;
using System.Runtime.CompilerServices;

namespace Neemle.OrmLite.Tests.Unit.Exclusive;

public sealed class GateRegistrySweepFlightTests
{
    private sealed class Box;

    private static readonly Func<Box> Create = static () => new Box();

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference Drop(GateRegistry<Box> registry, string key) => new(registry.GetOrCreate(key, Create));

    private static void CollectUntilDead(WeakReference probe)
    {
        for (var round = 0; round < 50 && probe.IsAlive; round++)
        {
            GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
        }
        Assert.False(probe.IsAlive, "something still keeps the dropped object");
    }

    private static void SetSweeping(GateRegistry<Box> registry, int value) =>
        typeof(GateRegistry<Box>).GetField("_sweeping", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(registry, value);

    [Fact(DisplayName = "while a sweep is in flight an add at the threshold starts no second sweep, and the next add"
        + " after it sweeps")]
    public void An_add_during_a_sweep_leaves_the_sweep_to_the_one_in_flight()
    {
        var registry = new GateRegistry<Box>(1);
        var dropped = Drop(registry, "dropped");
        CollectUntilDead(dropped);

        SetSweeping(registry, 1);
        var held = registry.GetOrCreate("held", Create);

        Assert.Equal(2, registry.Count);

        SetSweeping(registry, 0);
        var next = registry.GetOrCreate("next", Create);

        Assert.Equal(2, registry.Count);
        Assert.Same(held, registry.GetOrCreate("held", Create));
        Assert.Same(next, registry.GetOrCreate("next", Create));
    }
}
