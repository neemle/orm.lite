namespace Neemle.OrmLite.Tests.Unit.Gaps.SqlAndPostgresCore;

public sealed class LaneScopePeakTests
{
    private const int Rounds = 500;

    private const int LeasesPerThread = 2_000;

    [Fact(DisplayName = "leases taken from several threads at once are all counted and the peak loses none of them")]
    public void The_peak_survives_contention()
    {
        var threads = Math.Clamp(Environment.ProcessorCount, 2, 4);
        var scopes = Enumerable.Range(0, Rounds)
            .Select(_ => new DbLaneScope(DbLaneKind.Request, null))
            .ToArray();
        using var round = new Barrier(threads);
        var takers = Enumerable.Range(0, threads)
            .Select(_ => new Thread(() =>
            {
                foreach (var scope in scopes)
                {
                    round.SignalAndWait();
                    for (var lease = 0; lease < LeasesPerThread; lease++) scope.Acquire();
                }
            }))
            .ToArray();

        foreach (var taker in takers) taker.Start();
        foreach (var taker in takers) taker.Join();

        var taken = threads * LeasesPerThread;
        Assert.All(scopes, scope =>
        {
            Assert.Equal(taken, scope.HeldLeases);
            Assert.Equal(taken, scope.PeakLeases);
        });
    }
}
