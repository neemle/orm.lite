using System.Data.Common;
using Neemle.OrmLite.Tests.Unit.Doubles;

namespace Neemle.OrmLite.Tests.Unit.Runtime;

/// <summary>
/// ORML-119/120/121/127: the entity forms of OrmExec against a scripted ADO.NET double: what is sent, what comes back
/// onto the entity, and where the hooks run.
/// </summary>
public sealed class EntityWriteTests
{
    private static readonly Guid Id = Guid.Parse("00000000-0000-0000-0000-000000000001");

    internal sealed class Line
    {
        public string Code { get; set; } = "";

        public Guid OrderId { get; set; }

        public int Qty { get; set; }
    }

    internal sealed class Counter
    {
        public long Id { get; set; }

        public string Name { get; set; } = "";
    }

    internal sealed class Doc
    {
        public Guid Id { get; set; }

        public long Version { get; set; }

        public string Title { get; set; } = "";
    }

    private static object?[] LineValues(Line e) => [e.Code, e.OrderId, e.Qty];

    private static object?[] DocValues(Doc e) => [e.Id, e.Version, e.Title];

    private static Line MapLine(DbDataReader r) => new() { Code = r.GetString(0), OrderId = r.GetGuid(1), Qty = r.GetInt32(2) };

    [Fact(DisplayName = "AC-119-03 the update returns the affected row count, with no extra probe")]
    public async Task Update_returns_the_count()
    {
        var store = new FakeDatabase().Answer(0);
        await using var db = store.Context();

        var rows = await OrmExec.UpdateEntityAsync(db, Shapes.Line(), new Line { Code = "A", OrderId = Id }, LineValues);

        Assert.Equal(0, rows);
        Assert.Single(store.Executed);
    }

    [Fact(DisplayName = "AC-119-03 the delete returns the affected row count")]
    public async Task Delete_returns_the_count()
    {
        var store = new FakeDatabase().Answer(1);
        await using var db = store.Context();

        Assert.Equal(1, await OrmExec.DeleteEntityAsync(db, Shapes.Line(), [Id, "A"]));
        Assert.Equal("DELETE FROM \"lines\" WHERE \"order_id\" = @k0 AND \"code\" = @k1", store.Executed[0].Text);
    }

    [Fact(DisplayName = "AC-119-03 the get by the complete key returns null when no row matches, the mapped row otherwise")]
    public async Task Get_returns_null_or_the_row()
    {
        var store = new FakeDatabase()
            .Answer(FakeDatabase.Rows())
            .Answer(FakeDatabase.Rows([("code", "A"), ("order_id", Id), ("qty", 3)]));
        await using var db = store.Context();

        Assert.Null(await OrmExec.GetByKeyAsync(db, Shapes.Line(), [Id, "A"], MapLine));
        var found = await OrmExec.GetByKeyAsync(db, Shapes.Line(), [Id, "A"], MapLine);

        Assert.Equal(3, found!.Qty);
        Assert.Equal(Id, store.Executed[1].Values["k0"]);
        Assert.Equal("A", store.Executed[1].Values["k1"]);
    }

    [Fact(DisplayName = "AC-119-01 the borrowed-connection forms run on the given connection")]
    public async Task The_borrowed_forms_use_the_connection()
    {
        var store = new FakeDatabase().Answer(1).Answer(1).Answer(1).Answer(FakeDatabase.Rows());
        await using var db = store.Context();
        await using var conn = new FakeConnection(store);
        var line = new Line { Code = "A", OrderId = Id };

        await OrmExec.InsertEntityAsync(db, conn, Shapes.Line(), line, LineValues);
        Assert.Equal(1, await OrmExec.UpdateEntityAsync(db, conn, Shapes.Line(), line, LineValues));
        Assert.Equal(1, await OrmExec.DeleteEntityAsync(db, conn, Shapes.Line(), [Id, "A"]));
        Assert.Null(await OrmExec.GetByKeyAsync(db, conn, Shapes.Line(), [Id, "A"], MapLine));

        Assert.Equal(4, store.Executed.Count);
    }

    [Fact(DisplayName = "AC-119-01 the entity forms refuse a null context, connection or map")]
    public async Task Null_arguments_are_refused()
    {
        var store = new FakeDatabase();
        await using var db = store.Context();
        await using var conn = new FakeConnection(store);
        var line = new Line();

        await Assert.ThrowsAsync<ArgumentNullException>(() => OrmExec.InsertEntityAsync(null!, Shapes.Line(), line, LineValues));
        await Assert.ThrowsAsync<ArgumentNullException>(() => OrmExec.InsertEntityAsync(db, (DbConnection)null!, Shapes.Line(), line, LineValues));
        await Assert.ThrowsAsync<ArgumentNullException>(() => OrmExec.UpdateEntityAsync(null!, Shapes.Line(), line, LineValues));
        await Assert.ThrowsAsync<ArgumentNullException>(() => OrmExec.UpdateEntityAsync(db, (DbConnection)null!, Shapes.Line(), line, LineValues));
        await Assert.ThrowsAsync<ArgumentNullException>(() => OrmExec.DeleteEntityAsync(null!, Shapes.Line(), [Id, "A"]));
        await Assert.ThrowsAsync<ArgumentNullException>(() => OrmExec.DeleteEntityAsync(db, (DbConnection)null!, Shapes.Line(), [Id, "A"]));
        await Assert.ThrowsAsync<ArgumentNullException>(() => OrmExec.GetByKeyAsync(null!, Shapes.Line(), [Id, "A"], MapLine));
        await Assert.ThrowsAsync<ArgumentNullException>(() => OrmExec.GetByKeyAsync(null!, conn, Shapes.Line(), [Id, "A"], MapLine));
        await Assert.ThrowsAsync<ArgumentNullException>(() => OrmExec.GetByKeyAsync(db, null!, Shapes.Line(), [Id, "A"], MapLine));
        await Assert.ThrowsAsync<ArgumentNullException>(() => OrmExec.GetByKeyAsync<Line>(db, conn, Shapes.Line(), [Id, "A"], null!));
        Assert.Empty(store.Executed);
    }

    [Fact(DisplayName = "AC-120-02 the generated insert sets the key the database returned on the entity")]
    public async Task The_returned_key_is_set_on_the_entity()
    {
        var store = new FakeDatabase().Answer(42);
        await using var db = store.Context();
        var counter = new Counter { Name = "n" };

        await OrmExec.InsertEntityAsync(db, Shapes.Counter(), counter, c => [c.Id, c.Name], (c, key) => c.Id = key);

        Assert.Equal(42L, counter.Id);
        Assert.Equal("INSERT INTO \"counters\" (\"name\") VALUES (@p0) RETURNING \"id\"", store.Executed[0].Text);
    }

    [Fact(DisplayName = "AC-121-01 the insert of a versioned entity sets version 1 on it")]
    public async Task The_insert_sets_version_one()
    {
        var store = new FakeDatabase();
        await using var db = store.Context();
        var doc = new Doc { Id = Id, Version = 9 };

        await OrmExec.InsertEntityAsync(db, Shapes.Doc(), doc, DocValues, null, (d, v) => d.Version = v);

        Assert.Equal(1L, doc.Version);
        Assert.Equal(1L, store.Executed[0].Values["p1"]);
    }

    [Fact(DisplayName = "AC-121-01 one matched row: the update moves the entity to the next version")]
    public async Task The_update_moves_to_the_next_version()
    {
        var store = new FakeDatabase().Answer(1);
        await using var db = store.Context();
        var doc = new Doc { Id = Id, Version = 4 };

        await OrmExec.UpdateEntityAsync(db, Shapes.Doc(), doc, DocValues, (d, v) => d.Version = v);

        Assert.Equal(5L, doc.Version);
        Assert.Equal(4L, store.Executed[0].Values["v"]);
    }

    [Fact(DisplayName = "AC-121-02 no matched row: the update throws OptimisticConcurrencyException and keeps the version")]
    public async Task A_stale_update_throws()
    {
        var store = new FakeDatabase().Answer(0);
        await using var db = store.Context();
        var doc = new Doc { Id = Id, Version = 4 };

        var error = await Assert.ThrowsAsync<OptimisticConcurrencyException>(
            () => OrmExec.UpdateEntityAsync(db, Shapes.Doc(), doc, DocValues, (d, v) => d.Version = v));

        Assert.Equal("Doc", error.Entity);
        Assert.Contains("nothing was written", error.Message);
        Assert.Equal(4L, doc.Version);
        Assert.Single(store.Executed);
    }

    [Fact(DisplayName = "AC-121-02 the delete matches the version and throws when no row matched")]
    public async Task A_stale_delete_throws()
    {
        var store = new FakeDatabase().Answer(1).Answer(0);
        await using var db = store.Context();

        Assert.Equal(1, await OrmExec.DeleteEntityAsync(db, Shapes.Doc(), [Id], 4L));
        await Assert.ThrowsAsync<OptimisticConcurrencyException>(() => OrmExec.DeleteEntityAsync(db, Shapes.Doc(), [Id], 4L));
        Assert.Equal(4L, store.Executed[1].Values["v"]);
    }

    [Fact(DisplayName = "AC-120-02 an insert that returns no row reports it, never a key of 0, and leaves the entity's key")]
    public async Task An_empty_returning_is_refused()
    {
        var store = new FakeDatabase().Answer(null);
        await using var db = store.Context();
        var counter = new Counter { Id = 123, Name = "suppressed" };

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            OrmExec.InsertEntityAsync(db, Shapes.Counter(), counter, c => [c.Id, c.Name], (c, key) => c.Id = key));

        Assert.Contains("returned no key", error.Message);
        Assert.Equal(123L, counter.Id);
    }

    [Fact(DisplayName = "AC-120-02/121-01 a write whose shape hands back a key or a version needs its setter, refused before any hook or SQL")]
    public async Task A_missing_setter_is_refused_before_the_write()
    {
        var store = new FakeDatabase();
        await using var db = store.Context();
        var hooked = false;
        db.Subscribe(new Probe(() => hooked = true));

        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            OrmExec.InsertEntityAsync(db, Shapes.Counter(), new Counter(), c => [c.Id, c.Name]));
        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            OrmExec.InsertEntityAsync(db, Shapes.Doc(), new Doc(), DocValues));
        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            OrmExec.UpdateEntityAsync(db, Shapes.Doc(), new Doc(), DocValues));

        Assert.False(hooked);
        Assert.Empty(store.Executed);
    }

    private sealed class Probe(Action seen) : IEntitySubscriber<Doc>
    {
        public ValueTask BeforeInsertAsync(Doc entity)
        {
            seen();
            return default;
        }

        public ValueTask BeforeUpdateAsync(Doc entity)
        {
            seen();
            return default;
        }
    }

    [Fact(DisplayName = "AC-121-02 the row-form update of a versioned descriptor throws on a stale version, like the entity form")]
    public async Task The_row_update_keeps_the_version_contract()
    {
        var store = new FakeDatabase().Answer(1).Answer(0).Answer(0);
        await using var db = store.Context();

        await OrmExec.UpdateAsync(db, Shapes.Doc(), [Id, 1L, "fresh"]);
        await Assert.ThrowsAsync<OptimisticConcurrencyException>(() => OrmExec.UpdateAsync(db, Shapes.Doc(), [Id, 1L, "stale"]));
        await OrmExec.UpdateAsync(db, Shapes.Plain(), [Id, "no row, no version"]);

        Assert.Equal(3, store.Executed.Count);
    }

    [Fact(DisplayName = "AC-121-02 the row-form delete by a key alone refuses a versioned descriptor before any SQL")]
    public async Task The_row_delete_refuses_a_versioned_descriptor()
    {
        var store = new FakeDatabase().Answer(1);
        await using var db = store.Context();

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => OrmExec.DeleteAsync(db, Shapes.Doc(), Id));

        Assert.Contains("row version", error.Message);
        Assert.Empty(store.Executed);
        Assert.Equal(1, await OrmExec.DeleteAsync(db, Shapes.Plain(), Id));
    }

    [Fact(DisplayName = "AC-121-01 a version at long.MaxValue cannot advance: the update and the soft delete refuse it before any SQL")]
    public async Task The_largest_version_is_refused()
    {
        var store = new FakeDatabase().Answer(1);
        await using var db = store.Context();
        var doc = new Doc { Id = Id, Version = long.MaxValue, Title = "t" };

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            OrmExec.UpdateEntityAsync(db, Shapes.Doc(), doc, DocValues, (d, v) => d.Version = v));
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            OrmExec.DeleteEntityAsync(db, Shapes.SoftDoc(), [Id], long.MaxValue));

        Assert.Equal(long.MaxValue, doc.Version);
        Assert.Empty(store.Executed);
        Assert.Equal(1, await OrmExec.DeleteEntityAsync(db, Shapes.Doc(), [Id], long.MaxValue));
    }

    [Fact(DisplayName = "AC-119-01 a row the map cannot read fails the get by the complete key on both forms, and the next get still runs")]
    public async Task A_failing_map_fails_the_get()
    {
        var row = FakeDatabase.Rows([("code", "A"), ("order_id", Id), ("qty", 3)]);
        var store = new FakeDatabase().Answer(row).Answer(FakeDatabase.Rows([("code", "A"), ("order_id", Id), ("qty", 3)]))
            .Answer(FakeDatabase.Rows([("code", "A"), ("order_id", Id), ("qty", 3)]));
        await using var db = store.Context();
        await using var conn = new FakeConnection(store);

        await Assert.ThrowsAsync<FormatException>(() =>
            OrmExec.GetByKeyAsync<Line>(db, Shapes.Line(), [Id, "A"], _ => throw new FormatException("unreadable")));
        await Assert.ThrowsAsync<FormatException>(() =>
            OrmExec.GetByKeyAsync<Line>(db, conn, Shapes.Line(), [Id, "A"], _ => throw new FormatException("unreadable")));

        Assert.Equal(3, (await OrmExec.GetByKeyAsync(db, conn, Shapes.Line(), [Id, "A"], MapLine))!.Qty);
    }
}
