using System.Collections.Concurrent;
using System.Diagnostics;

namespace Neemle.OrmLite.Tests;

// The statement activities of ONE test, however many other tests end activities of the same source at the same time
// (ORML-303). An ActivityListener of the library's source "Neemle.OrmLite" is process-wide, so a plain capture also
// holds the activities of every other test that runs beside it, and an assertion that enumerates it while another
// thread adds to it throws "Collection was modified" or is satisfied by a foreign activity (a checkpoint statement is
// the same text in every maintenance test, so its text cannot tell whose it is). The own activities are told by TRACE
// IDENTITY: the helper starts a root activity of a source of its own, and the library starts its activities as
// children of Activity.Current, so everything the test's own awaited flow does shares the root's trace and nothing
// else does.
//
// Create it with `using var` in the TEST METHOD, before the work: the constructor is synchronous on purpose. An async
// factory would set Activity.Current only in its own copy of the execution context, and the test body would not
// inherit the root, so the capture would be empty. The name of the source is unique per instance.
public sealed class OwnActivities : IDisposable
{
    private readonly ActivitySource _source = new("Neemle.OrmLite.Tests.Own." + Guid.NewGuid().ToString("N"));

    private readonly ConcurrentQueue<(string? Statement, object? Operation)> _seen = new();

    private readonly ActivityListener _listener;

    private readonly Activity _root;

    private readonly Activity? _previous;

    public OwnActivities()
    {
        var own = _source.Name;
        _listener = new ActivityListener
        {
            ShouldListenTo = source => source.Name is "Neemle.OrmLite" || source.Name == own,
            Sample = static (ref ActivityCreationOptions<ActivityContext> _) =>
                ActivitySamplingResult.AllDataAndRecorded,
            ActivityStopped = Keep,
        };
        ActivitySource.AddActivityListener(_listener);
        // A fresh trace whatever Activity.Current holds when the helper is made: it is cleared for the start of the
        // root and put back by Dispose. Until the root exists the trace is the default one, which no activity has, so
        // nothing is kept before it.
        _previous = Activity.Current;
        Activity.Current = null;
        _root = _source.StartActivity("own-root")
            ?? throw new InvalidOperationException("the own activity source has no sampling listener");
        Trace = _root.TraceId;
    }

    public ActivityTraceId Trace { get; }

    // The (db.statement, orm.operation) tags of the activities of the library's source that ended on this trace so
    // far, as a copy that no other thread can change.
    public IReadOnlyList<(string? Statement, object? Operation)> Snapshot() => _seen.ToArray();

    private void Keep(Activity activity)
    {
        if (activity.TraceId != Trace || ReferenceEquals(activity.Source, _source)) return;
        _seen.Enqueue((activity.GetTagItem("db.statement") as string, activity.GetTagItem("orm.operation")));
    }

    public void Dispose()
    {
        _root.Dispose();
        Activity.Current = _previous;
        _listener.Dispose();
        _source.Dispose();
    }
}
