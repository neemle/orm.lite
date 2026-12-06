// ORML-430: replaces the assertion of the §803 FULL proposal of ORML-119/120/121/127 (FULL, round 2). Class, test name
// and call shapes are the proposal's; the assertion and its helpers are the item's DEV work under its TL decision, and
// it holds no absolute byte ceiling (a Debug build, another runtime or another JIT state moves one): it compares
// against figures measured in the same process (see the test).
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Neemle.OrmLite;
using Neemle.OrmLite.Tests.Unit.Doubles;
using Xunit;
using Xunit.Abstractions;

namespace Neemle.OrmLite.Tests.Unit.Runtime;

public sealed class EmptyDeleteHooksAllocationRound2Tests
{
    private readonly ITestOutputHelper _output;

    public EmptyDeleteHooksAllocationRound2Tests(ITestOutputHelper output) => _output = output;

    private sealed class Entity { }

    // Delete pairs per timed loop, rounds that only warm up (at most, they stop when two rounds agree) and rounds that
    // are measured.
    private const int Pairs = 1024;
    private const int MaxWarmUpRounds = 16;
    private const int MeasuredRounds = 5;

    private static readonly object[] NoSubscribers = [];

#if DEBUG
    private const string Configuration = "Debug";
#else
    private const string Configuration = "Release";
#endif

    // The write target of the snapshot loop: a store the JIT cannot drop, so the allocation it measures stays.
    private static object? _sink;

    [Fact]
    public async Task Empty_delete_hooks_should_not_allocate_key_snapshots()
    {
        await using var db = new FakeDatabase().Context();
        object?[] key = [1L];

        var m = Measure(db, key);

        // actual: the library's delete pair on an entity with no subscriber, the pair of the public OrmContext
        // overloads (the generated delete reaches the same EntityDeleteHooks<T>.RunAsync through the hooks overload, so
        // Of<T>(db) runs here once more per pair than in a generated delete; the control mirrors the measured pair).
        // control (C): the same async shape with no snapshot and no call into the library. snapshot (S): the two key
        // snapshots per delete that this test rejects, taken exactly as the hook takes one. Each is the smallest figure
        // over the measured rounds, taken on its own (the three can come from different rounds), in bytes per round of
        // Pairs pairs, so an allocation on every delete stays and tier-up noise goes. The library's own overhead on
        // this host (an async state machine per hook in a Debug build, none in Release) is inside C, so the first check
        // is "less than one snapshot beyond the control", never a byte count.
        //
        // What it sees: it rejects an allocation of half a snapshot per pair or more beyond the difference this host
        // shows between the library and its control (0 in Release, 8 B per pair measured in Debug), so one snapshot per
        // pair is the smallest regression it rejects in Release. An allocation below that, one empty array or one bare
        // key copy in only one hook, is not seen, and any allocation of the pair at or above it turns the test red,
        // not only a key snapshot.
        //
        // The control is a hand-written twin of the library's pair and nothing else keeps it a twin. A library pair
        // that gets cheaper than its control (a synchronous fast path, for one) would lower actual - control by the
        // difference and hide a regression of that size, so the second check turns a control that is more than a
        // quarter of a snapshot dearer than the library red. That red is NOT an allocation in src: nothing is wrong
        // with the library; re-measure and bring the control back to its shape in the same change. A drift and a
        // regression that land in the same change are not seen when the regression is within half a snapshot of the
        // drift.
        //
        // The warm-up that does not agree within MaxWarmUpRounds does not fail the test: it still decides on the
        // smallest figures (an allocation on every delete stays caught) and prints "Warm-up converged: False".
        var perPair = (double)Pairs;
        var message = $"Per delete pair, actual: {m.Actual / perPair:F1} B; control: {m.Control / perPair:F1} B; "
            + $"two key snapshots: {m.Snapshot / perPair:F1} B; actual - control must stay below half of the "
            + $"snapshots ({m.Snapshot / perPair / 2:F1} B): any allocation of the pair counts, not only a key "
            + $"snapshot. Warm-up converged: {m.Converged}. Runtime: {RuntimeInformation.FrameworkDescription}; "
            + $"build: {Configuration}.";
        _output.WriteLine(message);
        Assert.True(m.Snapshot > 0, "The snapshot unit measured 0 bytes, so the instrument is broken. " + message);
        Assert.True((m.Control - m.Actual) * 4 < m.Snapshot,
            "The control allocates a quarter of a snapshot or more above the library pair, so it no longer matches the "
            + "library's async shape and would hide a regression of that size; this is not an allocation in the "
            + "library: bring the control back to the library's shape. " + message);
        Assert.True((m.Actual - m.Control) * 2 < m.Snapshot, message);
    }

    // No await inside any timed loop: every call here completes synchronously, and the figure is this thread's.
    private static (long Actual, long Control, long Snapshot, bool Converged) Measure(OrmContext db, object?[] key)
    {
        (long Actual, long Control, long Snapshot) previous = (-1, -1, -1);
        var converged = false;
        for (var round = 0; round < MaxWarmUpRounds && !converged; round++)
        {
            var current = Round(db, key);
            converged = current == previous;
            previous = current;
        }

        var best = (Actual: long.MaxValue, Control: long.MaxValue, Snapshot: long.MaxValue);
        for (var round = 0; round < MeasuredRounds; round++)
        {
            var current = Round(db, key);
            best = (Math.Min(best.Actual, current.Actual), Math.Min(best.Control, current.Control),
                Math.Min(best.Snapshot, current.Snapshot));
        }
        return (best.Actual, best.Control, best.Snapshot, converged);
    }

    private static (long Actual, long Control, long Snapshot) Round(OrmContext db, object?[] key)
    {
        var start = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < Pairs; i++)
        {
            OrmSubscribers.BeforeDeleteAsync<Entity>(db, key).GetAwaiter().GetResult();
            OrmSubscribers.AfterDeleteAsync<Entity>(db, key, 1).GetAwaiter().GetResult();
        }
        var actual = GC.GetAllocatedBytesForCurrentThread() - start;

        start = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < Pairs; i++)
        {
            ControlBeforeAsync(key).GetAwaiter().GetResult();
            ControlAfterAsync(key, 1).GetAwaiter().GetResult();
        }
        var control = GC.GetAllocatedBytesForCurrentThread() - start;

        start = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < Pairs; i++)
        {
            _sink = Array.AsReadOnly((object?[])key.Clone());
            _sink = Array.AsReadOnly((object?[])key.Clone());
        }
        var snapshot = GC.GetAllocatedBytesForCurrentThread() - start;

        return (actual, control, snapshot);
    }

    // The control, written to be built the way the library's delete pair is built (an async ValueTask before-hook and a
    // Task<int> after-hook over an async run method that returns early with no subscriber), so the async overhead of a
    // build or a runtime is in both figures. It never calls the library: the instrument is not made of what it checks.
    // It mirrors BeforeDeleteAsync, AfterDeleteAsync and EntityDeleteHooks<T> of src/Runtime/OrmSubscribers.cs.
    private static async ValueTask<ControlHooks> ControlBeforeAsync(object?[] key)
    {
        var hooks = ControlHooks.Of(NoSubscribers);
        await hooks.RunAsync(key, static (_, _) => ValueTask.CompletedTask);
        return hooks;
    }

    private static Task<int> ControlAfterAsync(object?[] key, int rows) =>
        ControlAfterAsync(ControlHooks.Of(NoSubscribers), key, rows);

    private static async Task<int> ControlAfterAsync(ControlHooks hooks, object?[] key, int rows)
    {
        await hooks.RunAsync(key, static (_, _) => ValueTask.CompletedTask);
        return rows;
    }

    private sealed class ControlHooks
    {
        private static readonly ControlHooks None = new([]);

        private readonly object[] _subscribers;

        private ControlHooks(object[] subscribers) => _subscribers = subscribers;

        // Mirrors EntityDeleteHooks<T>.Of; the branch that creates an instance never runs here (symmetry only).
        internal static ControlHooks Of(object[] subscribers) =>
            subscribers.Length == 0 ? None : new(subscribers);

        // The lines after the early return never run here; they give this async method the locals the library's
        // method has, so its state machine in a Debug build is as large as the library's.
        internal async ValueTask RunAsync(object?[] key, Func<object, IReadOnlyList<object?>, ValueTask> hook)
        {
            if (_subscribers.Length == 0) return;
            IReadOnlyList<object?> copy = key;
            foreach (var subscriber in _subscribers) await hook(subscriber, copy);
        }
    }
}
