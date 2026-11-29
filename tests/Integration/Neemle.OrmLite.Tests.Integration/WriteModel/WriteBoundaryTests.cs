using System.Data.Common;
using Neemle.OrmLite.Generated;
using Neemle.OrmLite.Tests.Integration.Model;

namespace Neemle.OrmLite.Tests.Integration.WriteModel;

/// <summary>
/// ORML-119/120/121/127 at the edges, on a real engine: what a refused write leaves in the table, the identity and version
/// limits, the row forms of a versioned descriptor, and the write shapes together.
/// </summary>
public abstract class WriteBoundaryTests<TEngine>(TEngine engine) : EngineTests<TEngine>(engine) where TEngine : Engine
{
    /// <summary>Makes the next database-produced seat key the first one past int.MaxValue.</summary>
    protected abstract Task ExhaustSeatsAsync(OrmContext db);

    /// <summary>A trigger that makes the database insert no ticket titled 'suppressed', and so return no key.</summary>
    protected abstract string SuppressTicketsSql { get; }

    /// <summary>Makes the qty of the line coded 'bad' a value the entity cannot read as an int.</summary>
    protected abstract string UnreadableLineSql { get; }

    private static readonly GraphSavePlan Plan = new(GraphSaveIntents.Empty, GraphSavePermissions.None,
        new GraphSaveLimits(new GraphSaveTraversalLimits(8, 20, 20), new GraphSaveWorkLimits(20, 20, 50)));

    // A generic call site, which ORMLITE043 cannot see: the runtime refuses the type on its own.
    private static Task<GraphSaveResult> GraphSaveAsync<T>(OrmContext db, T root, GraphSaveIntent intent) where T : class =>
        GraphSave.SaveAsync(db, new GraphSaveRequest<T>(root, intent, Plan));

    private Task<long> CountAsync(string table, string title) =>
        Engine.ScalarAsync("SELECT COUNT(*) FROM " + table + " WHERE title = '" + title + "'");

    [SkippableFact(DisplayName = "AC-120/121 a graph save of a generated-key or versioned entity is refused before any write")]
    public async Task A_graph_save_of_the_write_model_is_refused()
    {
        var db = Db;
        var doc = new Doc { Id = Guid.NewGuid(), Title = "graph-start" };
        await DocOrm.InsertAsync(db, doc);
        var stale = (await DocOrm.GetAsync(db, doc.Id))!;
        stale.Title = "graph-stale";

        var ticket = await Assert.ThrowsAsync<GraphSaveException>(() =>
            GraphSaveAsync(db, new Ticket { Title = "graph-ticket" }, GraphSaveIntent.Insert));
        var versioned = await Assert.ThrowsAsync<GraphSaveException>(() => GraphSaveAsync(db, stale, GraphSaveIntent.Update));

        Assert.Equal(GraphSaveError.UnsupportedMapping, ticket.Error);
        Assert.Equal(GraphSaveOutcome.NotStarted, versioned.Outcome);
        Assert.Equal(0, await CountAsync("it_tickets", "graph-ticket"));
        Assert.Equal("graph-start", (await DocOrm.GetAsync(db, doc.Id))!.Title);
    }

    [SkippableFact(DisplayName = "AC-119-01 a row the entity cannot read fails the get by the complete key, and the connection stays usable")]
    public async Task An_unreadable_row_fails_the_get_and_frees_the_connection()
    {
        var db = Db;
        var order = Guid.NewGuid();
        await LineOrm.InsertAsync(db, new Line { OrderId = order, Code = "bad", Qty = 1 });
        await LineOrm.InsertAsync(db, new Line { OrderId = order, Code = "good", Qty = 2 });
        await Engine.ScalarAsync(UnreadableLineSql);
        await using var conn = await db.DataSource.OpenConnectionAsync();

        await Assert.ThrowsAnyAsync<Exception>(() => LineOrm.GetAsync(db, order, "bad"));
        await Assert.ThrowsAnyAsync<Exception>(() => LineOrm.GetAsync(db, conn, order, "bad"));

        Assert.Equal(2, (await LineOrm.GetAsync(db, conn, order, "good"))!.Qty);
    }

    [SkippableFact(DisplayName = "AC-120-02 a key the database produced is never handed out again after its row is deleted")]
    public async Task A_produced_key_is_not_reused()
    {
        var db = Db;
        var first = new Ticket { Title = "reuse-1" };
        var second = new Ticket { Title = "reuse-2" };
        await TicketOrm.InsertAsync(db, first);
        await TicketOrm.InsertAsync(db, second);
        await TicketOrm.DeleteAsync(db, second.Id);
        var third = new Ticket { Title = "reuse-3" };

        await TicketOrm.InsertAsync(db, third);

        Assert.True(third.Id > second.Id, "key " + second.Id + " was handed out again");
    }

    [SkippableFact(DisplayName = "AC-120-02 an int key past int.MaxValue fails on the insert itself: no row, and the entity keeps its key")]
    public async Task An_int_key_past_its_range_writes_nothing()
    {
        var db = Db;
        await ExhaustSeatsAsync(db);
        var seat = new Seat { Row = "past-int" };

        await Assert.ThrowsAnyAsync<DbException>(() => SeatOrm.InsertAsync(db, seat));

        Assert.Equal(0, seat.Id);
        Assert.Equal(0, await Engine.ScalarAsync("SELECT COUNT(*) FROM it_seats WHERE \"row\" = 'past-int'"));
    }

    [SkippableFact(DisplayName = "AC-120-02 an insert the database turned down returns no key: it throws, never a key of 0")]
    public async Task An_insert_that_returns_no_key_throws()
    {
        var db = Db;
        await Engine.ScalarAsync(SuppressTicketsSql);
        var ticket = new Ticket { Title = "suppressed" };

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => TicketOrm.InsertAsync(db, ticket));

        Assert.Contains("returned no key", error.Message);
        Assert.Equal(0, ticket.Id);
        Assert.Equal(0, await CountAsync("it_tickets", "suppressed"));
    }

    [SkippableFact(DisplayName = "AC-121-01 a row at version long.MaxValue is not changed: the update and the soft delete refuse it")]
    public async Task The_largest_version_is_refused()
    {
        var db = Db;
        var doc = new Doc { Id = Guid.NewGuid(), Title = "at-max" };
        var soft = new SoftDoc { Id = Guid.NewGuid(), Title = "soft-at-max" };
        await DocOrm.InsertAsync(db, doc);
        await SoftDocOrm.InsertAsync(db, soft);
        await Engine.ScalarAsync("UPDATE it_docs SET version = 9223372036854775807 WHERE title = 'at-max'");
        doc.Version = long.MaxValue;
        doc.Title = "wrapped";

        await Assert.ThrowsAsync<InvalidOperationException>(() => DocOrm.UpdateAsync(db, doc));
        // Refused before any SQL, so neither a conflict (the stored version is 1) nor a stamp: the row stays live.
        await Assert.ThrowsAsync<InvalidOperationException>(() => SoftDocOrm.DeleteAsync(db, soft.Id, long.MaxValue));

        Assert.Equal(long.MaxValue, doc.Version);
        Assert.Equal(1, await Engine.ScalarAsync("SELECT COUNT(*) FROM it_docs WHERE title = 'at-max' AND version = 9223372036854775807"));
        Assert.NotNull(await SoftDocOrm.GetAsync(db, soft.Id));
        Assert.Equal(1, await DocOrm.DeleteAsync(db, doc.Id, long.MaxValue));
    }

    [SkippableFact(DisplayName = "AC-121-02 the row forms keep the version: a stale row update throws, a delete by key alone is refused")]
    public async Task The_row_forms_keep_the_version()
    {
        var db = Db;
        var doc = new Doc { Id = Guid.NewGuid(), Title = "row-form" };
        await DocOrm.InsertAsync(db, doc);
        var ticket = new Ticket { Title = "row-ticket" };
        await TicketOrm.InsertAsync(db, ticket);

        await Assert.ThrowsAsync<OptimisticConcurrencyException>(() =>
            OrmExec.UpdateAsync(db, DocOrm.Descriptor, DocOrm.Values(new Doc { Id = doc.Id, Version = 5, Title = "stale" })));
        var refused = await Assert.ThrowsAsync<InvalidOperationException>(() => OrmExec.DeleteAsync(db, DocOrm.Descriptor, doc.Id));
        ticket.Title = "row-ticket-2";
        await OrmExec.UpdateAsync(db, TicketOrm.Descriptor, TicketOrm.Values(ticket));

        Assert.Contains("row version", refused.Message);
        Assert.Equal("row-form", (await DocOrm.GetAsync(db, doc.Id))!.Title);
        Assert.Equal("row-ticket-2", (await TicketOrm.GetAsync(db, ticket.Id))!.Title);
    }

    [SkippableFact(DisplayName = "AC-120/121 an entity write without the setter its shape needs is refused before the row is written")]
    public async Task A_missing_setter_writes_nothing()
    {
        var db = Db;
        var doc = new Doc { Id = Guid.NewGuid(), Title = "no-setter" };

        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            OrmExec.InsertEntityAsync(db, TicketOrm.Descriptor, new Ticket { Title = "no-setter" }, TicketOrm.Values));
        await Assert.ThrowsAsync<ArgumentNullException>(() => OrmExec.InsertEntityAsync(db, DocOrm.Descriptor, doc, DocOrm.Values));
        await DocOrm.InsertAsync(db, doc);
        doc.Title = "changed";
        await Assert.ThrowsAsync<ArgumentNullException>(() => OrmExec.UpdateEntityAsync(db, DocOrm.Descriptor, doc, DocOrm.Values));

        Assert.Equal(0, await CountAsync("it_tickets", "no-setter"));
        Assert.Equal("no-setter", (await DocOrm.GetAsync(db, doc.Id))!.Title);
    }

    private sealed class Retarget(long other) : IEntitySubscriber<Ticket>
    {
        public ValueTask BeforeDeleteAsync(IReadOnlyList<object?> key)
        {
            if (key is object?[] array) array[0] = other;
            return default;
        }
    }

    [SkippableFact(DisplayName = "AC-127-01 a BeforeDelete hook gets a copy of the key and cannot turn the delete onto another row")]
    public async Task A_delete_hook_cannot_retarget_the_delete()
    {
        var plain = Db;
        var victim = new Ticket { Title = "victim" };
        var target = new Ticket { Title = "target" };
        await TicketOrm.InsertAsync(plain, victim);
        await TicketOrm.InsertAsync(plain, target);
        await using var db = await Engine.OpenAsync();
        db.Subscribe(new Retarget(victim.Id));

        Assert.Equal(1, await TicketOrm.DeleteAsync(db, target.Id));

        Assert.NotNull(await TicketOrm.GetAsync(plain, victim.Id));
        Assert.Null(await TicketOrm.GetAsync(plain, target.Id));
    }

    private sealed class Order(List<string> lines) : IEntitySubscriber<Doc>
    {
        public ValueTask BeforeUpdateAsync(Doc entity)
        {
            lines.Add("before");
            return default;
        }

        public ValueTask AfterUpdateAsync(Doc entity)
        {
            lines.Add("after");
            return default;
        }
    }

    [SkippableFact(DisplayName = "AC-121-02/127-02 a version conflict runs the Before hooks, throws, and runs no After hook")]
    public async Task A_conflict_skips_the_after_hooks()
    {
        _ = Db;
        await using var db = await Engine.OpenAsync();
        var lines = new List<string>();
        db.Subscribe(new Order(lines));
        var doc = new Doc { Id = Guid.NewGuid(), Title = "conflict" };
        await DocOrm.InsertAsync(db, doc);
        doc.Version = 9;

        await Assert.ThrowsAsync<OptimisticConcurrencyException>(() => DocOrm.UpdateAsync(db, doc));

        Assert.Equal(["before"], lines);
    }

    [SkippableFact(DisplayName = "AC-119/120/121 a generated key with a version, and a composite key with a version, work together")]
    public async Task The_write_shapes_combine()
    {
        var db = Db;
        var ticket = new VersionedTicket { Title = "x" };
        await VersionedTicketOrm.InsertAsync(db, ticket);
        ticket.Title = "y";
        await VersionedTicketOrm.UpdateAsync(db, ticket);
        var order = Guid.NewGuid();
        var line = new VersionedLine { OrderId = order, Code = "A", Qty = 1 };
        await VersionedLineOrm.InsertAsync(db, line);
        await VersionedLineOrm.InsertAsync(db, new VersionedLine { OrderId = order, Code = "B", Qty = 2 });
        line.Qty = 5;

        Assert.True(ticket.Id > 0);
        Assert.Equal(2, ticket.Version);
        await Assert.ThrowsAsync<OptimisticConcurrencyException>(() =>
            VersionedTicketOrm.UpdateAsync(db, new VersionedTicket { Id = ticket.Id, Version = 1, Title = "z" }));
        Assert.Equal(1, await VersionedLineOrm.UpdateAsync(db, line));
        Assert.Equal(2, line.Version);
        await Assert.ThrowsAsync<OptimisticConcurrencyException>(() => VersionedLineOrm.DeleteAsync(db, order, "A", 1));
        Assert.Equal(1, await VersionedLineOrm.DeleteAsync(db, order, "A", 2));
        Assert.Equal(2, (await VersionedLineOrm.GetAsync(db, order, "B"))!.Qty);
        Assert.Equal(1, await VersionedTicketOrm.DeleteAsync(db, ticket.Id, 2));
    }
}

public sealed class SqliteWriteBoundaryTests(SqliteEngine engine) : WriteBoundaryTests<SqliteEngine>(engine)
{
    protected override Task ExhaustSeatsAsync(OrmContext db) =>
        Engine.ScalarAsync("INSERT INTO it_seats (id, \"row\") VALUES (2147483647, 'last')");

    protected override string UnreadableLineSql => "UPDATE it_lines SET qty = 9999999999 WHERE code = 'bad'";

    protected override string SuppressTicketsSql =>
        "CREATE TRIGGER it_suppress BEFORE INSERT ON it_tickets WHEN NEW.title = 'suppressed' BEGIN SELECT RAISE(IGNORE); END";
}

public sealed class PostgresWriteBoundaryTests(PostgresEngine engine) : WriteBoundaryTests<PostgresEngine>(engine)
{
    protected override async Task ExhaustSeatsAsync(OrmContext db)
    {
        await Engine.ScalarAsync("ALTER TABLE it_seats ALTER COLUMN id RESTART WITH 2147483647");
        await SeatOrm.InsertAsync(db, new Seat { Row = "last" });
    }

    protected override string UnreadableLineSql =>
        "ALTER TABLE it_lines ALTER COLUMN qty DROP NOT NULL; UPDATE it_lines SET qty = NULL WHERE code = 'bad'";

    protected override string SuppressTicketsSql =>
        "CREATE FUNCTION it_suppress() RETURNS trigger LANGUAGE plpgsql AS $$ BEGIN "
        + "IF NEW.title = 'suppressed' THEN RETURN NULL; END IF; RETURN NEW; END $$; "
        + "CREATE TRIGGER it_suppress BEFORE INSERT ON it_tickets FOR EACH ROW EXECUTE FUNCTION it_suppress()";
}
