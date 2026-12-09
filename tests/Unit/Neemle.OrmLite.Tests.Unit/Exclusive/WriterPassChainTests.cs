using System.Runtime.CompilerServices;

namespace Neemle.OrmLite.Tests.Unit.Exclusive;

// ORML-439 (m27 of the ORML-141 round 2 mutants): the writer pass is a chain, and the documented guarantee is that it
// cannot grow: a pass that begins points at the nearest pass that is still ACTIVE, so an ended pass is not retained
// by the flow and an active one is never skipped. A long-lived worker that writes in a loop would otherwise keep one
// object per write reachable from its AsyncLocal for as long as it lives, and every gate entry (Holds) would walk all
// of them. The guarantee is observed through the garbage collector, with no reflection: the passes of a flow are
// begun and ended through a helper that keeps nothing but a weak reference, and what the collector can still reach
// afterwards is counted.
public sealed class WriterPassChainTests
{
    private const int Passes = 1000;

    // A pass, begun in this flow (the AsyncLocal is the caller's: this method is not async), activated and ended.
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference OnePass(DatabaseGate gate)
    {
        var pass = WriterPass.Begin(gate);
        pass.Activate();
        pass.End();
        return new WeakReference(pass);
    }

    private static void Collect()
    {
        for (var round = 0; round < 3; round++)
        {
            GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
        }
    }

    [Fact(DisplayName = "a thousand passes begun and ended in one flow are not retained (at most the last one is " +
        "reachable), and a pass that is still active is never skipped by the chain")]
    public async Task Ended_passes_are_not_retained_and_an_active_one_is_not_skipped()
    {
        // The flow is a task of its own: its ExecutionContext is a copy, so the passes never leak to another test.
        await Task.Run(() =>
        {
            var gate = DatabaseGate.For(null);
            var outer = WriterPass.Begin(gate);
            outer.Activate();
            var passes = new WeakReference[Passes];
            for (var i = 0; i < passes.Length; i++) passes[i] = OnePass(gate);

            Collect();

            var alive = passes.Count(p => p.IsAlive);
            Assert.True(alive <= 1, $"{alive} of {Passes} ended passes are still reachable from the flow, 1 at most");
            Assert.True(WriterPass.Holds(gate), "the active outer pass is no longer reachable from the flow");
            outer.End();
            Assert.False(WriterPass.Holds(gate), "the outer pass was ended and still counts");
            GC.KeepAlive(outer);
        });
    }
}
