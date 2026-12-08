using System.Diagnostics;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Maintenance;

// ORML-303: the helper that keeps the statement activities of ONE test (tests/Common/OwnActivities.cs) while other
// threads end activities of the same source. The foreign threads are started with the execution context flow
// suppressed, so Activity.Current is null on them and their activities start traces of their own, as another test's
// would. The foreign activity carries the statement and the operation tag that the checkpoint assertions look for, so
// a snapshot that let one through would satisfy them.
public sealed class OwnActivitiesTests
{
    private const string Library = "Neemle.OrmLite";

    private const string ForeignStatement = "PRAGMA wal_checkpoint(TRUNCATE)";

    private const int Reads = 200;

    [Fact(DisplayName = "the snapshot is read 200 times while other threads end activities of the library's source:" +
        " no exception, no foreign activity, the own activity present")]
    public void Foreign_churn_never_reaches_the_snapshot()
    {
        using var churn = new ForeignChurn(threads: 2);
        using var capture = new OwnActivities();
        using var source = new ActivitySource(Library);
        using (var own = source.StartActivity("own"))
        {
            Assert.NotNull(own);
            own.SetTag("db.statement", "INSERT INTO own VALUES (1)");
        }

        var reads = 0;
        var foreign = 0;
        var clock = Stopwatch.StartNew();
        while (reads < Reads || churn.Ended < 2000)
        {
            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(60), "the foreign threads ended only " + churn.Ended);
            foreach (var seen in capture.Snapshot())
                if (seen.Statement == ForeignStatement || seen.Operation is "Checkpoint") foreign++;
            reads++;
        }

        var snapshot = capture.Snapshot();
        Assert.Equal(0, foreign);
        Assert.True(churn.Ended >= 2000, "the foreign activities ended: " + churn.Ended);
        var only = Assert.Single(snapshot);
        Assert.Equal("INSERT INTO own VALUES (1)", only.Statement);
        Assert.Null(only.Operation);
    }

    [Fact(DisplayName = "an activity that a foreign thread ends with the checkpoint tag is not in the snapshot, as " +
        "the checkpoint assertion of the maintenance tests looks for it")]
    public void A_foreign_checkpoint_does_not_satisfy_the_checkpoint_assertion()
    {
        using var churn = new ForeignChurn(threads: 2);
        using var capture = new OwnActivities();
        var clock = Stopwatch.StartNew();
        while (churn.Ended < 500)
        {
            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(60), "the foreign threads ended only " + churn.Ended);
            Thread.Sleep(1);
        }

        var tags = capture.Snapshot().Select(a => a.Operation).ToList();

        Assert.DoesNotContain("Checkpoint", tags);
        Assert.Empty(capture.Snapshot());
    }

    [Fact(DisplayName = "an activity of the test's own flow is kept after an await and on another thread of its own" +
        " task, where Activity.Current has flowed")]
    public async Task Activities_of_the_own_flow_are_kept_across_awaits()
    {
        using var capture = new OwnActivities();
        await Task.Yield();
        await Task.Run(() =>
        {
            using var activity = new ActivitySource(Library).StartActivity("own");
            Assert.NotNull(activity);
            activity.SetTag("db.statement", "SELECT own");
            activity.SetTag("orm.operation", "Checkpoint");
        });

        var seen = Assert.Single(capture.Snapshot());
        Assert.Equal("SELECT own", seen.Statement);
        Assert.Equal("Checkpoint", seen.Operation);
    }

    [Fact(DisplayName = "the root starts a trace of its own under an ambient activity, and Dispose puts that ambient" +
        " activity back")]
    public void The_ambient_activity_is_set_aside_and_restored()
    {
        using var outerSource = new ActivitySource("Neemle.OrmLite.Tests.Unit.Ambient." + Guid.NewGuid().ToString("N"));
        using var outerListener = new ActivityListener
        {
            ShouldListenTo = source => source.Name == outerSource.Name,
            Sample = static (ref ActivityCreationOptions<ActivityContext> _) =>
                ActivitySamplingResult.AllDataAndRecorded,
        };
        ActivitySource.AddActivityListener(outerListener);
        using var outer = outerSource.StartActivity("outer");
        Assert.NotNull(outer);
        Assert.Same(outer, Activity.Current);

        var capture = new OwnActivities();
        var rootCurrent = Activity.Current;
        var trace = capture.Trace;
        capture.Dispose();

        Assert.NotNull(rootCurrent);
        Assert.NotEqual(outer.TraceId, trace);
        Assert.Equal(trace, rootCurrent.TraceId);
        Assert.True(rootCurrent.IsStopped);
        Assert.Same(outer, Activity.Current);
    }

    [Fact(DisplayName = "two helpers do not see each other's activities, each keeps the ones of its own trace")]
    public void Two_helpers_keep_their_own_activities_apart()
    {
        using var source = new ActivitySource(Library);
        using var first = new OwnActivities();
        Emit(source, "first");
        using var second = new OwnActivities();
        Emit(source, "second");

        Assert.NotEqual(first.Trace, second.Trace);
        Assert.Equal("first", Assert.Single(first.Snapshot()).Statement);
        Assert.Equal("second", Assert.Single(second.Snapshot()).Statement);
    }

    private static void Emit(ActivitySource source, string statement)
    {
        using var activity = source.StartActivity("emitted");
        Assert.NotNull(activity);
        activity.SetTag("db.statement", statement);
    }

    // Threads that end activities of the library's source in a loop, with no ambient activity.
    private sealed class ForeignChurn : IDisposable
    {
        private readonly ActivitySource _source = new(Library);

        private readonly List<Thread> _threads = [];

        private volatile bool _stop;

        private long _ended;

        public ForeignChurn(int threads)
        {
            for (var i = 0; i < threads; i++)
            {
                var thread = new Thread(Run) { IsBackground = true };
                _threads.Add(thread);
                using (ExecutionContext.SuppressFlow()) thread.Start();
            }
        }

        public long Ended => Interlocked.Read(ref _ended);

        private void Run()
        {
            Activity.Current = null;
            while (!_stop)
            {
                using var activity = _source.StartActivity("foreign");
                if (activity is not null)
                {
                    activity.SetTag("db.statement", ForeignStatement);
                    activity.SetTag("orm.operation", "Checkpoint");
                    Interlocked.Increment(ref _ended);
                }
                Thread.Yield();
            }
        }

        public void Dispose()
        {
            _stop = true;
            foreach (var thread in _threads) thread.Join();
            _source.Dispose();
        }
    }
}
