using Neemle.OrmLite.Tests.Unit.Doubles;

namespace Neemle.OrmLite.Tests.Unit.Runtime;

/// <summary>ORML-127 AC-127-01/02/03: registration, order, mutation and failure of the lifecycle hooks.</summary>
public sealed class SubscriberTests
{
    private static readonly Guid Id = Guid.Parse("00000000-0000-0000-0000-000000000001");

    private static object?[] Values(EntityWriteTests.Doc e) => [e.Id, e.Version, e.Title];

    private sealed class Recorder(string name, List<string> trace) : IEntitySubscriber<EntityWriteTests.Doc>
    {
        public Func<EntityWriteTests.Doc, ValueTask>? Before { get; init; }

        public Func<EntityWriteTests.Doc, ValueTask>? After { get; init; }

        public ValueTask BeforeInsertAsync(EntityWriteTests.Doc entity) => Note("before insert " + entity.Title, entity, Before);

        public ValueTask AfterInsertAsync(EntityWriteTests.Doc entity) => Note("after insert " + entity.Version, entity, After);

        public ValueTask BeforeUpdateAsync(EntityWriteTests.Doc entity) => Note("before update " + entity.Version, entity, Before);

        public ValueTask AfterUpdateAsync(EntityWriteTests.Doc entity) => Note("after update " + entity.Version, entity, After);

        public ValueTask BeforeDeleteAsync(IReadOnlyList<object?> key)
        {
            trace.Add(name + " before delete " + key[0]);
            return default;
        }

        public ValueTask AfterDeleteAsync(IReadOnlyList<object?> key)
        {
            trace.Add(name + " after delete " + key.Count);
            return default;
        }

        private ValueTask Note(string what, EntityWriteTests.Doc entity, Func<EntityWriteTests.Doc, ValueTask>? then)
        {
            trace.Add(name + " " + what);
            return then?.Invoke(entity) ?? default;
        }
    }

    private sealed class Silent : IEntitySubscriber<EntityWriteTests.Doc>;

    // What the generated DeleteAsync of a versioned entity does: its delete hooks around the complete-key delete.
    private static async Task<int> DeleteAsync(OrmContext db, long version) =>
        await OrmSubscribers.AfterDeleteAsync(await OrmSubscribers.BeforeDeleteAsync<EntityWriteTests.Doc>(db, OrmExec.Row(Id)),
            OrmExec.Row(Id), await OrmExec.DeleteEntityAsync(db, Shapes.Doc(), OrmExec.Row(Id), version));

    [Fact(DisplayName = "AC-127-01 hooks run in registration order around each generated write, typed per entity")]
    public async Task Hooks_run_in_order_around_the_write()
    {
        var trace = new List<string>();
        var store = new FakeDatabase().Answer(1).Answer(1).Answer(1);
        await using var db = store.Context();
        db.Subscribe(new Recorder("one", trace)).Subscribe(new Recorder("two", trace));
        var doc = new EntityWriteTests.Doc { Id = Id, Title = "t" };

        await OrmExec.InsertEntityAsync(db, Shapes.Doc(), doc, Values, null, (d, v) => d.Version = v);
        await OrmExec.UpdateEntityAsync(db, Shapes.Doc(), doc, Values, (d, v) => d.Version = v);
        await DeleteAsync(db, doc.Version);

        Assert.Equal(
        [
            "one before insert t", "two before insert t", "one after insert 1", "two after insert 1",
            "one before update 1", "two before update 1", "one after update 2", "two after update 2",
            "one before delete " + Id, "two before delete " + Id, "one after delete 1", "two after delete 1",
        ], trace);
    }

    [Fact(DisplayName = "AC-127-03 a Before hook may change the entity, and the change is what is written")]
    public async Task A_before_hook_change_is_written()
    {
        var store = new FakeDatabase();
        await using var db = store.Context();
        db.Subscribe(new Recorder("stamp", []) { Before = d => { d.Title = "stamped"; return default; } });

        await OrmExec.InsertEntityAsync(db, Shapes.Doc(), new EntityWriteTests.Doc { Id = Id, Title = "t" }, Values, null, (d, v) => d.Version = v);

        Assert.Equal("stamped", store.Executed[0].Values["p2"]);
    }

    [Fact(DisplayName = "AC-127-02 a Before hook that throws aborts the call: no SQL is sent and no later hook runs")]
    public async Task A_throwing_before_hook_sends_nothing()
    {
        var trace = new List<string>();
        var store = new FakeDatabase();
        await using var db = store.Context();
        db.Subscribe(new Recorder("veto", trace) { Before = _ => throw new InvalidOperationException("veto") })
            .Subscribe(new Recorder("next", trace));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            OrmExec.UpdateEntityAsync(db, Shapes.Doc(), new EntityWriteTests.Doc { Id = Id }, Values, (d, v) => d.Version = v));

        Assert.Empty(store.Executed);
        Assert.Equal(["veto before update 0"], trace);
    }

    [Fact(DisplayName = "AC-127-02 an After hook that throws reaches the caller after the write happened")]
    public async Task A_throwing_after_hook_follows_the_write()
    {
        var store = new FakeDatabase();
        await using var db = store.Context();
        db.Subscribe(new Recorder("late", []) { After = _ => throw new InvalidOperationException("late") });
        var doc = new EntityWriteTests.Doc { Id = Id, Title = "t" };

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            OrmExec.InsertEntityAsync(db, Shapes.Doc(), doc, Values, null, (d, v) => d.Version = v));

        Assert.Single(store.Executed);
        Assert.Equal(1L, doc.Version);
    }

    [Fact(DisplayName = "AC-127-01 a subscriber that implements no hook changes nothing; other types and contexts are not affected")]
    public async Task Default_hooks_do_nothing_and_registrations_are_scoped()
    {
        var trace = new List<string>();
        var store = new FakeDatabase();
        await using var db = store.Context();
        await using var other = store.Context();
        db.Subscribe(new Silent());
        other.Subscribe(new Recorder("other context", trace));
        db.Subscribe<EntityWriteTests.Line>(new LineRecorder(trace));
        var doc = new EntityWriteTests.Doc { Id = Id, Title = "t" };

        await OrmExec.InsertEntityAsync(db, Shapes.Doc(), doc, Values, null, (d, v) => d.Version = v);
        await OrmExec.UpdateEntityAsync(db, Shapes.Doc(), doc, Values, (d, v) => d.Version = v);
        await DeleteAsync(db, 2L);

        Assert.Empty(trace);
        Assert.Equal(3, store.Executed.Count);
    }

    [Fact(DisplayName = "AC-127-01 a context with subscribers for one type runs none for another type")]
    public async Task Another_type_runs_no_hooks()
    {
        var trace = new List<string>();
        var store = new FakeDatabase();
        await using var db = store.Context();
        db.Subscribe(new Recorder("doc", trace));

        await OrmExec.InsertEntityAsync(db, Shapes.Line(), new EntityWriteTests.Line { Code = "A" }, l => [l.Code, l.OrderId, l.Qty]);

        Assert.Empty(trace);
        Assert.Single(store.Executed);
    }

    [Fact(DisplayName = "AC-127-01 registration refuses a null context or subscriber")]
    public async Task Registration_refuses_null()
    {
        await using var db = new FakeDatabase().Context();

        Assert.Throws<ArgumentNullException>(() => OrmSubscribers.Subscribe(null!, new Silent()));
        Assert.Throws<ArgumentNullException>(() => db.Subscribe<EntityWriteTests.Doc>(null!));
    }

    private sealed class LineRecorder(List<string> trace) : IEntitySubscriber<EntityWriteTests.Line>
    {
        public ValueTask BeforeInsertAsync(EntityWriteTests.Line entity)
        {
            trace.Add("line");
            return default;
        }
    }

    private sealed class Retarget(List<string> trace) : IEntitySubscriber<EntityWriteTests.Doc>
    {
        public ValueTask BeforeDeleteAsync(IReadOnlyList<object?> key)
        {
            trace.Add("array " + (key is object?[]) + ", read-only " + ((ICollection<object?>)key).IsReadOnly);
            return default;
        }
    }

    [Fact(DisplayName = "AC-127-01 a delete hook gets a read-only copy of the key, so it cannot change the row the delete removes")]
    public async Task A_delete_hook_gets_a_read_only_copy()
    {
        var trace = new List<string>();
        await using var db = new FakeDatabase().Context();
        db.Subscribe(new Retarget(trace));
        var key = OrmExec.Row(Id);

        await OrmSubscribers.BeforeDeleteAsync<EntityWriteTests.Doc>(db, key);

        Assert.Equal(["array False, read-only True"], trace);
        Assert.Equal(Id, key[0]);
        Assert.Equal(7, await OrmSubscribers.AfterDeleteAsync<EntityWriteTests.Doc>(db, key, 7));
        await Assert.ThrowsAsync<ArgumentNullException>(() => OrmSubscribers.BeforeDeleteAsync<EntityWriteTests.Doc>(null!, key).AsTask());
        await Assert.ThrowsAsync<ArgumentNullException>(() => OrmSubscribers.AfterDeleteAsync<EntityWriteTests.Doc>((OrmContext)null!, key, 1));
        await Assert.ThrowsAsync<ArgumentNullException>(
            () => OrmSubscribers.AfterDeleteAsync((EntityDeleteHooks<EntityWriteTests.Doc>)null!, key, 1));
    }

    private sealed class Enlisting(OrmContext db, List<string> trace) : IEntitySubscriber<EntityWriteTests.Doc>
    {
        public ValueTask BeforeDeleteAsync(IReadOnlyList<object?> key)
        {
            db.Subscribe(new Recorder("late", trace));
            trace.Add("enlist");
            return default;
        }
    }

    [Fact(DisplayName = "AC-127-01 a subscriber registered by a BeforeDelete hook gets neither hook of that delete, both of the next (QA round 3, R2-6)")]
    public async Task A_subscriber_registered_during_a_delete_waits_for_the_next()
    {
        var trace = new List<string>();
        await using var db = new FakeDatabase().Context();
        db.Subscribe(new Enlisting(db, trace));

        await DeleteAsync(db, 1);
        trace.Add("next");
        await DeleteAsync(db, 1);

        Assert.Equal(["enlist", "next", "enlist", "late before delete " + Id, "late after delete 1"], trace);
    }

    [Fact(DisplayName = "AC-127-01 a subscriber registered after a call runs from the next call on")]
    public async Task A_later_registration_applies_to_the_next_call()
    {
        var trace = new List<string>();
        var store = new FakeDatabase();
        await using var db = store.Context();
        db.Subscribe(new Recorder("first", trace));
        var doc = new EntityWriteTests.Doc { Id = Id, Title = "t" };

        await OrmExec.InsertEntityAsync(db, Shapes.Doc(), doc, Values, null, (d, v) => d.Version = v);
        db.Subscribe(new Recorder("second", trace));
        await OrmExec.InsertEntityAsync(db, Shapes.Doc(), doc, Values, null, (d, v) => d.Version = v);

        Assert.Equal(["first before insert t", "first after insert 1", "first before insert t", "second before insert t",
            "first after insert 1", "second after insert 1"], trace);
    }

    private static async Task<long> AllocatedFor(int count)
    {
        await using var db = new FakeDatabase().Context();
        var subscriber = new Silent();
        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var i = 0; i < count; i++) db.Subscribe(subscriber);
        return GC.GetAllocatedBytesForCurrentThread() - before;
    }

    [Fact(DisplayName = "AC-127-01 registering N subscribers costs work in proportion to N, not N squared")]
    public async Task Registration_grows_linearly()
    {
        _ = await AllocatedFor(128);
        var small = await AllocatedFor(1024);
        var large = await AllocatedFor(2048);

        Assert.True(large <= 3 * small, "doubling the registrations allocated " + small + " -> " + large + " bytes");
    }
}
