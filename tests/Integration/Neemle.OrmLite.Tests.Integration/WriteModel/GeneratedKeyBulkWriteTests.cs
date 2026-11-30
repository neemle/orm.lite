using Neemle.OrmLite.Generated;
using Neemle.OrmLite.Tests.Integration.Model;

namespace Neemle.OrmLite.Tests.Integration.WriteModel;

/// <summary>
/// ORML-252 on a real engine: for a [DatabaseGenerated] entity, a bulk insert or upsert row that names the key and an
/// assignment to the key are refused before any SQL on both providers, and a bulk insert that leaves the key out lets
/// the database number the rows, so a later generated insert still gets a fresh key (it used to fail with 23505 on
/// PostgreSQL once an explicit key had passed the identity).
/// </summary>
public abstract class GeneratedKeyBulkWriteTests<TEngine>(TEngine engine) : EngineTests<TEngine>(engine)
    where TEngine : Engine
{
    // A type registered by hand, without a descriptor: it declares no generated key, so its rows are not refused.
    private sealed class HandTicket
    {
        public long Id { get; set; }

        public string Title { get; set; } = "";
    }

    private async Task<long> CountAsync(string title) =>
        await Engine.ScalarAsync("SELECT COUNT(*) FROM it_tickets WHERE title = '" + title + "'");

    [SkippableFact(DisplayName = "ORML-252 an InsertManyAsync or UpsertAsync row naming the generated key is refused and writes nothing")]
    public async Task A_row_naming_the_key_writes_nothing()
    {
        var db = Db;
        var title = "refused-" + Guid.NewGuid().ToString("N");

        var bulk = await Assert.ThrowsAsync<ArgumentException>(() => TicketOrm.Query(db).InsertManyAsync([
            new Row<Ticket>().With(t => t.Title, title),
            new Row<Ticket>().With(t => t.Id, 900_000L).With(t => t.Title, title),
        ]));
        var upsert = await Assert.ThrowsAsync<ArgumentException>(() => TicketOrm.Query(db).UpsertAsync(
            new Row<Ticket>().With(t => t.Id, 900_001L).With(t => t.Title, title), [t => t.Id], OnConflict.DoNothing));
        var set = await Assert.ThrowsAsync<ArgumentException>(() => TicketOrm.Query(db).UpsertAsync(
            new Row<Ticket>().With(t => t.Title, title), [t => t.Title], OnConflict.DoUpdate,
            [UpsertSet<Ticket>.Inserted(t => t.Title), UpsertSet<Ticket>.Increment(t => t.Id, 1)]));

        Assert.Contains("\"id\" is the database-generated key of Ticket", bulk.Message, StringComparison.Ordinal);
        Assert.Equal("rows", bulk.ParamName);
        Assert.Equal("row", upsert.ParamName);
        Assert.Equal("sets", set.ParamName);
        Assert.Equal(0, await CountAsync(title));
    }

    [SkippableFact(DisplayName = "ORML-252 a Set of the generated key is refused and changes nothing; a Set of another column runs")]
    public async Task A_set_of_the_key_changes_nothing()
    {
        var db = Db;
        var ticket = new Ticket { Title = "set-" + Guid.NewGuid().ToString("N") };
        await TicketOrm.InsertAsync(db, ticket);

        var error = Assert.Throws<ArgumentException>(
            () => TicketOrm.Query(db).Where(t => t.Id == ticket.Id).Set(t => t.Id, ticket.Id + 1000));
        Assert.Equal(1, await TicketOrm.Query(db).Where(t => t.Id == ticket.Id).Set(t => t.Title, "renamed").UpdateAsync());

        Assert.Equal("column", error.ParamName);
        Assert.Equal("renamed", (await TicketOrm.GetAsync(db, ticket.Id))!.Title);
    }

    [SkippableFact(DisplayName = "ORML-252 after a bulk insert that leaves the key out, a generated insert still gets a fresh key")]
    public async Task A_bulk_insert_without_the_key_keeps_the_identity_in_step()
    {
        var db = Db;
        var title = "bulk-" + Guid.NewGuid().ToString("N");
        var first = new Ticket { Title = title };
        await TicketOrm.InsertAsync(db, first);

        Assert.Equal(2, await TicketOrm.Query(db).InsertManyAsync([
            new Row<Ticket>().With(t => t.Title, title),
            new Row<Ticket>().With(t => t.Title, title),
        ]));
        var next = new Ticket { Title = title };
        await TicketOrm.InsertAsync(db, next);

        Assert.True(next.Id > first.Id + 2);
        Assert.Equal(4, await CountAsync(title));
        Assert.Equal(title, (await TicketOrm.GetAsync(db, next.Id))!.Title);
    }

    [SkippableFact(DisplayName = "ORML-252 an entity whose key is not generated, and a type registered without a descriptor, keep the key they are given")]
    public void Other_keys_are_written_as_given()
    {
        var db = Db;
        OrmMeta.Register<HandTicket>("it_tickets", p => p == "Id" ? "id" : "title", ["id", "title"]);

        var hand = new Query<HandTicket>(db, _ => new HandTicket())
            .CompileInsertMany([new Row<HandTicket>().With(h => h.Id, 7L).With(h => h.Title, "hand")]);
        var doc = DocOrm.Query(db)
            .CompileInsertMany([new Row<Doc>().With(d => d.Id, Guid.NewGuid()).With(d => d.Title, "doc")]);

        Assert.Contains("\"id\"", hand.Text, StringComparison.Ordinal);
        Assert.Contains("\"id\"", doc.Text, StringComparison.Ordinal);
    }
}

public sealed class SqliteGeneratedKeyBulkWriteTests(SqliteEngine engine) : GeneratedKeyBulkWriteTests<SqliteEngine>(engine);

public sealed class PostgresGeneratedKeyBulkWriteTests(PostgresEngine engine) : GeneratedKeyBulkWriteTests<PostgresEngine>(engine);
