using System.Collections.Concurrent;

namespace Neemle.OrmLite.Tests.Unit.Gaps.SqlAndPostgresCore;

public sealed class LaneScopePeakTests
{
    private const int Rounds = 100;

    private const int LeasesPerThread = 500;

    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    [Fact]
    [Trait("Provenance", "ORML-341 FULL R2 MUT-01")]
    public void Reacquiring_below_the_previous_peak_keeps_that_peak()
    {
        var scope = new DbLaneScope(DbLaneKind.Request, null);

        scope.Acquire();
        scope.Acquire();
        scope.Acquire();
        scope.Release();
        scope.Release();

        Assert.Equal((1, 3), (scope.HeldLeases, scope.PeakLeases));

        scope.Acquire();

        Assert.Equal((2, 3), (scope.HeldLeases, scope.PeakLeases));
    }

    [Fact(DisplayName = "the peak stays where it was when a lease is returned and taken again, and rises past it after")]
    public void The_peak_is_kept_and_raised()
    {
        var scope = new DbLaneScope(DbLaneKind.Request, null);

        scope.Acquire();
        scope.Acquire();
        scope.Release();
        var returned = (scope.HeldLeases, scope.PeakLeases);
        scope.Release();
        scope.Acquire();
        var below = (scope.HeldLeases, scope.PeakLeases);
        scope.Acquire();
        var again = (scope.HeldLeases, scope.PeakLeases);
        scope.Acquire();

        Assert.Equal((1, 2), returned);
        Assert.Equal((1, 2), below);
        Assert.Equal((2, 2), again);
        Assert.Equal((3, 3), (scope.HeldLeases, scope.PeakLeases));
    }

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
