using Neemle.OrmLite.Generated;
using Neemle.OrmLite.Tests.Integration.Model;

namespace Neemle.OrmLite.Tests.Integration.WriteModel;

/// <summary>ORML-127 AC-127-01/02/03/04 on a real engine: hooks around the generated CRUD and what reaches the table.</summary>
public abstract class LifecycleHookTests<TEngine>(TEngine engine) : EngineTests<TEngine>(engine) where TEngine : Engine
{
    private sealed class Trace(string name, List<string> lines) : IEntitySubscriber<Ticket>
    {
        public bool VetoUpdate { get; init; }

        public bool FailAfterInsert { get; init; }

        public ValueTask BeforeInsertAsync(Ticket entity)
        {
            entity.Title += "+" + name;
            lines.Add(name + " before insert");
            return default;
        }

        public ValueTask AfterInsertAsync(Ticket entity)
        {
            lines.Add(name + " after insert " + (entity.Id > 0));
            return FailAfterInsert ? throw new InvalidOperationException("after") : default;
        }

        public ValueTask BeforeUpdateAsync(Ticket entity)
        {
            lines.Add(name + " before update");
            return VetoUpdate ? throw new InvalidOperationException("veto") : default;
        }

        public ValueTask AfterUpdateAsync(Ticket entity)
        {
            lines.Add(name + " after update");
            return default;
        }

        public ValueTask BeforeDeleteAsync(IReadOnlyList<object?> key)
        {
            lines.Add(name + " before delete");
            return default;
        }

        public ValueTask AfterDeleteAsync(IReadOnlyList<object?> key)
        {
            lines.Add(name + " after delete");
            return default;
        }
    }

    [SkippableFact(DisplayName = "AC-127-01/03 hooks run in registration order; a Before change is what the table holds")]
    public async Task Hooks_run_in_order_and_before_changes_are_written()
    {
        var plain = Db;
        var lines = new List<string>();
        await using var db = await Engine.OpenAsync();
        db.Subscribe(new Trace("a", lines)).Subscribe(new Trace("b", lines));
        var ticket = new Ticket { Title = "t" };

        await TicketOrm.InsertAsync(db, ticket);
        Assert.Equal("t+a+b", (await TicketOrm.GetAsync(plain, ticket.Id))!.Title);
        await TicketOrm.UpdateAsync(db, ticket);
        await TicketOrm.DeleteAsync(db, ticket.Id);

        Assert.Equal(
        [
            "a before insert", "b before insert", "a after insert True", "b after insert True",
            "a before update", "b before update", "a after update", "b after update",
            "a before delete", "b before delete", "a after delete", "b after delete",
        ], lines);
        Assert.Null(await TicketOrm.GetAsync(plain, ticket.Id));
    }

    // Implements no hook: the interface's own no-op hooks run.
    private sealed class Quiet : IEntitySubscriber<Ticket>;

    [SkippableFact(DisplayName = "AC-127-01 a subscriber of no hook changes nothing, and hooks of one type do not run for another")]
    public async Task Quiet_and_unrelated_writes_are_untouched()
    {
        _ = Db;
        var lines = new List<string>();
        await using var db = await Engine.OpenAsync();
        db.Subscribe(new Quiet()).Subscribe(new Trace("t", lines));
        var ticket = new Ticket { Title = "q" };
        var doc = new Doc { Id = Guid.NewGuid(), Title = "unrelated" };

        await TicketOrm.InsertAsync(db, ticket);
        await TicketOrm.UpdateAsync(db, ticket);
        await TicketOrm.DeleteAsync(db, ticket.Id);
        await DocOrm.InsertAsync(db, doc);

        Assert.Equal(6, lines.Count);
        Assert.Equal("unrelated", (await DocOrm.GetAsync(db, doc.Id))!.Title);
    }

    [SkippableFact(DisplayName = "AC-127-02 a Before hook that throws sends nothing: the row keeps its stored values")]
    public async Task A_veto_sends_nothing()
    {
        var plain = Db;
        var ticket = new Ticket { Title = "kept" };
        await TicketOrm.InsertAsync(plain, ticket);
        await using var db = await Engine.OpenAsync();
        db.Subscribe(new Trace("v", []) { VetoUpdate = true });

        ticket.Title = "lost";
        await Assert.ThrowsAsync<InvalidOperationException>(() => TicketOrm.UpdateAsync(db, ticket));

        Assert.Equal("kept", (await TicketOrm.GetAsync(plain, ticket.Id))!.Title);
    }

    [SkippableFact(DisplayName = "AC-127-02 an After hook that throws reaches the caller; the row was written")]
    public async Task A_late_failure_follows_the_write()
    {
        _ = Db;
        await using var db = await Engine.OpenAsync();
        db.Subscribe(new Trace("late", []) { FailAfterInsert = true });
        var ticket = new Ticket { Title = "late" };

        await Assert.ThrowsAsync<InvalidOperationException>(() => TicketOrm.InsertAsync(db, ticket));

        Assert.Equal("late+late", (await TicketOrm.GetAsync(db, ticket.Id))!.Title);
    }

    private sealed class Enlisting(OrmContext db, List<string> lines) : IEntitySubscriber<Ticket>
    {
        public ValueTask BeforeDeleteAsync(IReadOnlyList<object?> key)
        {
            db.Subscribe(new Trace("late", lines));
            lines.Add("enlist");
            return default;
        }
    }

    [SkippableFact(DisplayName = "AC-127-01 a subscriber registered by a BeforeDelete hook gets neither hook of that delete (QA round 3, R2-6)")]
    public async Task A_subscriber_registered_during_a_delete_waits_for_the_next()
    {
        var plain = Db;
        var lines = new List<string>();
        await using var db = await Engine.OpenAsync();
        db.Subscribe(new Enlisting(db, lines));
        var first = new Ticket { Title = "first" };
        var second = new Ticket { Title = "second" };
        await TicketOrm.InsertAsync(plain, first);
        await TicketOrm.InsertAsync(plain, second);

        Assert.Equal(1, await TicketOrm.DeleteAsync(db, first.Id));
        lines.Add("next");
        Assert.Equal(1, await TicketOrm.DeleteAsync(db, second.Id));

        Assert.Equal(["enlist", "next", "enlist", "late before delete", "late after delete"], lines);
        Assert.Null(await TicketOrm.GetAsync(plain, second.Id));
    }

    [SkippableFact(DisplayName = "AC-127-01 a hand-written delete runs the delete hooks of the subscribers registered at each call")]
    public async Task A_hand_written_delete_runs_the_hooks()
    {
        var plain = Db;
        var lines = new List<string>();
        await using var db = await Engine.OpenAsync();
        db.Subscribe(new Trace("h", lines));
        var ticket = new Ticket { Title = "hand" };
        await TicketOrm.InsertAsync(plain, ticket);
        var key = OrmExec.Row(ticket.Id);

        await OrmSubscribers.BeforeDeleteAsync<Ticket>(db, key);
        var rows = await OrmSubscribers.AfterDeleteAsync<Ticket>(db, key,
            await OrmExec.DeleteAsync(db, TicketOrm.Descriptor, ticket.Id));

        Assert.Equal(1, rows);
        Assert.Equal(["h before delete", "h after delete"], lines);
        Assert.Null(await TicketOrm.GetAsync(plain, ticket.Id));
    }
}

public sealed class SqliteLifecycleHookTests(SqliteEngine engine) : LifecycleHookTests<SqliteEngine>(engine);

public sealed class PostgresLifecycleHookTests(PostgresEngine engine) : LifecycleHookTests<PostgresEngine>(engine);
