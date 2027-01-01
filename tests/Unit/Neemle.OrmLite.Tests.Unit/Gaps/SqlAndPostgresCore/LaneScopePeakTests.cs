using System.Collections.Concurrent;

namespace Neemle.OrmLite.Tests.Unit.Gaps.SqlAndPostgresCore;

public sealed class LaneScopePeakTests
{
    private const int Rounds = 500;

    private const int LeasesPerThread = 2_000;

    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    [Fact(DisplayName = "leases taken from several threads at once are all counted and the peak loses none of them")]
    public void The_peak_survives_contention()
    {
        var threads = Math.Clamp(Environment.ProcessorCount, 2, 4);
        var scopes = Enumerable.Range(0, Rounds)
            .Select(_ => new DbLaneScope(DbLaneKind.Request, null))
            .ToArray();
        var round = new Barrier(threads);
        var stop = new CancellationTokenSource();
        var failures = new ConcurrentQueue<Exception>();

        void Take()
        {
            try
            {
                foreach (var scope in scopes)
                {
                    if (!round.SignalAndWait(Patience, stop.Token))
                        throw new TimeoutException("a round was never joined by every thread");
                    for (var lease = 0; lease < LeasesPerThread; lease++) scope.Acquire();
                }
            }
            catch (Exception failure)
            {
                failures.Enqueue(failure);
                stop.Cancel();
            }
        }

        var takers = Enumerable.Range(0, threads)
            .Select(_ => new Thread(Take) { IsBackground = true })
            .ToArray();

        foreach (var taker in takers) taker.Start();
        foreach (var taker in takers)
            if (!taker.Join(Patience))
                stop.Cancel();

        Assert.Empty(failures);
        Assert.All(takers, taker => Assert.False(taker.IsAlive, "a thread never finished"));
        round.Dispose();
        stop.Dispose();
        var taken = threads * LeasesPerThread;
        Assert.All(scopes, scope =>
        {
            Assert.Equal(taken, scope.HeldLeases);
            Assert.Equal(taken, scope.PeakLeases);
        });
    }
}
