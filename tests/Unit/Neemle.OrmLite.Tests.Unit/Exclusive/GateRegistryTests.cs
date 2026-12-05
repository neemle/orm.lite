using System.Collections.Concurrent;
using System.Reflection;
using System.Runtime.CompilerServices;

namespace Neemle.OrmLite.Tests.Unit.Exclusive;

// ORML-445 and ORML-413 (ADR 0abf08b0, D1-D3, D7): the weak-value registry of the gates, on a PRIVATE instance with a
// small minimum, so no other test's keys are in it. An object created in a NoInlining helper and dropped is unreachable
// for the collector; a probe (a WeakReference the test keeps) says when it is gone, so no test waits for a fixed time.
public sealed class GateRegistryTests
{
    private static int s_next;

    private sealed class Box
    {
        internal int Id { get; } = Interlocked.Increment(ref s_next);
    }

    private static readonly Func<Box> Create = static () => new Box();

    private static void CollectUntilDead(params WeakReference[] probes)
    {
        for (var round = 0; round < 50 && probes.Any(p => p.IsAlive); round++)
        {
            GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
        }
        Assert.All(probes, p => Assert.False(p.IsAlive, "something still keeps the dropped object"));
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference Drop(GateRegistry<Box> registry, string key) => Drop(registry, key, out _);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference Drop(GateRegistry<Box> registry, string key, out int id)
    {
        var box = registry.GetOrCreate(key, Create);
        id = box.Id;
        return new WeakReference(box);
    }

    [Fact(DisplayName = "a key gives one instance while the caller holds it, also across a collection")]
    public void Identity_while_held()
    {
        var registry = new GateRegistry<Box>(1000);
        var held = registry.GetOrCreate("a", Create);

        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        GC.WaitForPendingFinalizers();
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);

        Assert.Same(held, registry.GetOrCreate("a", Create));
        Assert.Equal(1, registry.Count);
        GC.KeepAlive(held);
    }

    [Fact(DisplayName = "a key whose instance was dropped and collected gives a new instance, and the registry holds"
        + " one entry")]
    public void New_instance_after_drop()
    {
        var registry = new GateRegistry<Box>(1000);
        var probe = Drop(registry, "a", out var firstId);
        CollectUntilDead(probe);

        var again = registry.GetOrCreate("a", Create);

        Assert.NotEqual(firstId, again.Id);
        Assert.Equal(1, registry.Count);
        Assert.Same(again, registry.GetOrCreate("a", Create));
    }

    [Fact(DisplayName = "Sweep removes the shells of the collected instances and only them, and returns how many")]
    public void Sweep_removes_only_dead_shells()
    {
        var registry = new GateRegistry<Box>(1000);
        var held = registry.GetOrCreate("live", Create);
        var dead = new[] { Drop(registry, "a"), Drop(registry, "b") };
        CollectUntilDead(dead);
        Assert.Equal(3, registry.Count);

        Assert.Equal(2, registry.Sweep());

        Assert.Equal(1, registry.Count);
        Assert.Same(held, registry.GetOrCreate("live", Create));
        Assert.Equal(0, registry.Sweep());
        GC.KeepAlive(held);
    }

    [Fact(DisplayName = "the entries stay bounded when many distinct keys are used and dropped: the sweep runs by"
        + " itself")]
    public void Count_is_bounded()
    {
        const int Minimum = 8;
        const int Live = 5;
        var registry = new GateRegistry<Box>(Minimum);
        var held = Enumerable.Range(0, Live).Select(i => registry.GetOrCreate("live-" + i, Create)).ToArray();
        var peak = 0;

        for (var i = 0; i < 60; i++)
        {
            CollectUntilDead(Drop(registry, "dead-" + i));
            peak = Math.Max(peak, registry.Count);
        }

        Assert.True(peak <= 2 * Minimum + Live, "the registry held " + peak + " entries for " + Live + " live keys");
        Assert.True(registry.Count <= 2 * Minimum + Live);
        Assert.All(held, h => Assert.NotNull(h));
        GC.KeepAlive(held);
    }

    [Fact(DisplayName = "the sweep threshold follows the live entries (twice what stays), so many live keys do not"
        + " sweep again and again")]
    public void Threshold_follows_live_entries()
    {
        var registry = new GateRegistry<Box>(4);
        var held = Enumerable.Range(0, 20).Select(i => registry.GetOrCreate("live-" + i, Create)).ToList();
        var dead = Enumerable.Range(0, 5).Select(i => Drop(registry, "dead-" + i)).ToArray();
        CollectUntilDead(dead);

        held.Add(registry.GetOrCreate("live-20", Create));

        Assert.Equal(26, registry.Count);
        for (var i = 21; i < 27; i++) held.Add(registry.GetOrCreate("live-" + i, Create));
        Assert.Equal(27, registry.Count);
        GC.KeepAlive(held);
    }

    [Fact(DisplayName = "a creator that loses the add race drops its fresh instance and returns the winner's")]
    public void Add_race_loser_takes_the_winner()
    {
        var registry = new GateRegistry<Box>(1000);
        Box? winner = null;
        var loser = new Box();

        var result = registry.GetOrCreate("a", () =>
        {
            winner ??= registry.GetOrCreate("a", Create);
            return loser;
        });

        Assert.Same(winner, result);
        Assert.NotSame(loser, result);
        Assert.Equal(1, registry.Count);
    }

    [Fact(DisplayName = "a creator that loses the replace race against a dead entry never overwrites the replacement")]
    public void Replace_race_loser_takes_the_replacement()
    {
        var registry = new GateRegistry<Box>(1000);
        var probe = Drop(registry, "a");
        CollectUntilDead(probe);
        Box? replacement = null;
        var loser = new Box();

        var result = registry.GetOrCreate("a", () =>
        {
            replacement ??= registry.GetOrCreate("a", Create);
            return loser;
        });

        Assert.Same(replacement, result);
        Assert.Same(replacement, registry.GetOrCreate("a", Create));
        Assert.Equal(1, registry.Count);
    }

    // The key comparer of the test's map runs a hook each time the map hashes a key, which is the first thing a remove
    // does (after Sweep has seen the entry dead and before it removes it): the window of the race, made deterministic.
    private sealed class HookedComparer : IEqualityComparer<string>
    {
        internal Action<string>? OnHash { get; set; }

        public bool Equals(string? x, string? y) => string.Equals(x, y, StringComparison.Ordinal);

        public int GetHashCode(string key)
        {
            OnHash?.Invoke(key);
            return StringComparer.Ordinal.GetHashCode(key);
        }
    }

    [Fact(DisplayName = "Sweep never removes an entry that a racing creator replaced after Sweep saw the old one dead")]
    public void Sweep_removes_only_the_exact_dead_pair()
    {
        var registry = new GateRegistry<Box>(1000);
        var comparer = new HookedComparer();
        typeof(GateRegistry<Box>).GetField("_entries", BindingFlags.Instance | BindingFlags.NonPublic)!
            .SetValue(registry, new ConcurrentDictionary<string, WeakReference<Box>>(comparer));
        var probe = Drop(registry, "a");
        CollectUntilDead(probe);
        Box? replacement = null;
        comparer.OnHash = key =>
        {
            comparer.OnHash = null;
            replacement = registry.GetOrCreate(key, Create);
        };

        Assert.Equal(0, registry.Sweep());

        Assert.NotNull(replacement);
        Assert.Same(replacement, registry.GetOrCreate("a", Create));
        Assert.Equal(1, registry.Count);
    }

    [Fact(DisplayName = "a minimum below one is refused")]
    public void Minimum_is_at_least_one() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new GateRegistry<Box>(0));

    // The collector and the sweeper of the race test: a collection every 64th turn, a sweep every turn.
    private static void Housekeep(GateRegistry<Box> registry, CancellationToken stop)
    {
        for (var turn = 1; !stop.IsCancellationRequested; turn++)
        {
            if (turn % 64 == 0) GC.Collect(0, GCCollectionMode.Forced, blocking: true);
            registry.Sweep();
        }
    }

    // Takes the instance of each key and looks the key up again while holding it: both must be one instance.
    private static int Hold(GateRegistry<Box> registry, string[] keys, int rounds)
    {
        var violations = 0;
        for (var round = 0; round < rounds; round++)
            foreach (var key in keys)
            {
                var box = registry.GetOrCreate(key, Create);
                Thread.Yield();
                if (!ReferenceEquals(box, registry.GetOrCreate(key, Create))) violations++;
                GC.KeepAlive(box);
            }
        return violations;
    }

    [Fact(DisplayName = "racing creators, a collector and a sweeper never split one key: a holder's instance is the"
        + " registry's current one")]
    public async Task Racing_creators_never_split_a_key()
    {
        var registry = new GateRegistry<Box>(4);
        var keys = Enumerable.Range(0, 6).Select(i => "race-" + i).ToArray();
        using var stop = new CancellationTokenSource();

        var housekeeper = Task.Run(() => Housekeep(registry, stop.Token));
        var workers = Enumerable.Range(0, 3).Select(_ => Task.Run(() => Hold(registry, keys, 2000))).ToArray();
        var violations = await Task.WhenAll(workers).WaitAsync(Wait.Bound * 3);
        await stop.CancelAsync();
        await housekeeper.WaitAsync(Wait.Bound);

        Assert.Equal(0, violations.Sum());
    }

    // The count the automatic sweep is driven from, read by name on an instance of the test's own (the map's own Count
    // takes every lock, so the registry keeps this one).
    private static int Counted(GateRegistry<Box> registry) =>
        (int)typeof(GateRegistry<Box>).GetField("_size", BindingFlags.Instance | BindingFlags.NonPublic)!
            .GetValue(registry)!;

    [Fact(DisplayName = "the counted size that drives the automatic sweep is exactly the number of entries, also across"
        + " the replacement of a reclaimed instance")]
    public void Counted_size_tracks_the_entries_across_a_replace()
    {
        var registry = new GateRegistry<Box>(1000);

        var held = registry.GetOrCreate("live", Create);
        Assert.Equal(registry.Count, Counted(registry));
        var first = Drop(registry, "a");
        Assert.Equal(registry.Count, Counted(registry));
        CollectUntilDead(first);
        Assert.Equal(registry.Count, Counted(registry));

        var again = registry.GetOrCreate("a", Create);

        Assert.Equal(registry.Count, Counted(registry));
        Assert.Equal(0, registry.Sweep());
        Assert.Equal(2, registry.Count);
        Assert.Equal(2, Counted(registry));
        Assert.NotSame(held, again);
        GC.KeepAlive(held);
        GC.KeepAlive(again);
    }
}
