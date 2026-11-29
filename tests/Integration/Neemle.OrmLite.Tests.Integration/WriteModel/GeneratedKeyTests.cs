using Neemle.OrmLite.Generated;
using Neemle.OrmLite.Tests.Integration.Model;

namespace Neemle.OrmLite.Tests.Integration.WriteModel;

/// <summary>ORML-120 AC-120-01/02 on a real engine: the database's key comes back onto the entity.</summary>
public abstract class GeneratedKeyTests<TEngine>(TEngine engine) : EngineTests<TEngine>(engine) where TEngine : Engine
{
    protected abstract string IdentitySql { get; }

    protected abstract string IdentityAnswer { get; }

    [SkippableFact(DisplayName = "AC-120-02 the insert leaves the key out and sets the key the database produced; get, update and delete then hit that row")]
    public async Task The_produced_key_addresses_the_row()
    {
        var db = Db;
        var first = new Ticket { Title = "first" };
        var second = new Ticket { Title = "second" };

        await TicketOrm.InsertAsync(db, first);
        await TicketOrm.InsertAsync(db, second);

        Assert.True(first.Id > 0);
        Assert.True(second.Id > first.Id);
        Assert.Equal("first", (await TicketOrm.GetAsync(db, first.Id))!.Title);
        first.Title = "changed";
        await TicketOrm.UpdateAsync(db, first);
        Assert.Equal("changed", (await TicketOrm.GetAsync(db, first.Id))!.Title);
        Assert.Equal(1, await TicketOrm.DeleteAsync(db, first.Id));
        Assert.Null(await TicketOrm.GetAsync(db, first.Id));
        Assert.Equal("second", (await TicketOrm.GetAsync(db, second.Id))!.Title);
    }

    [SkippableFact(DisplayName = "AC-120-02 an int key is produced and set the same way, through the connection overload too")]
    public async Task An_int_key_is_produced()
    {
        var db = Db;
        await using var conn = await db.DataSource.OpenConnectionAsync();
        var seat = new Seat { Row = "A" };

        await SeatOrm.InsertAsync(db, conn, seat);

        Assert.True(seat.Id > 0);
        Assert.Equal("A", (await SeatOrm.GetAsync(db, conn, seat.Id))!.Row);
    }

    [SkippableFact(DisplayName = "AC-120-01 the fresh baseline declares the provider's native identity")]
    public async Task The_baseline_declares_the_identity()
    {
        _ = Db;

        Assert.Contains(IdentityAnswer, await Engine.TextAsync(IdentitySql));
    }
}

public sealed class SqliteGeneratedKeyTests(SqliteEngine engine) : GeneratedKeyTests<SqliteEngine>(engine)
{
    protected override string IdentitySql => "SELECT sql FROM sqlite_master WHERE name = 'it_tickets'";

    protected override string IdentityAnswer => "\"id\" integer NOT NULL PRIMARY KEY AUTOINCREMENT";
}

public sealed class PostgresGeneratedKeyTests(PostgresEngine engine) : GeneratedKeyTests<PostgresEngine>(engine)
{
    protected override string IdentitySql =>
        "SELECT is_identity || ':' || identity_generation FROM information_schema.columns WHERE table_name = 'it_tickets' AND column_name = 'id'";

    protected override string IdentityAnswer => "YES:BY DEFAULT";
}
