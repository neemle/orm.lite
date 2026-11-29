using Neemle.OrmLite.Generated;
using Neemle.OrmLite.Tests.Integration.Model;

namespace Neemle.OrmLite.Tests.Integration.WriteModel;

/// <summary>
/// ORML-266 (fresh §803 pass 3 round 2 P3R2-F3) on a real engine: rows that name no column insert every column's
/// default through DEFAULT VALUES, one statement per row in one transaction, so N such rows get N fresh identities on
/// both providers. One statement of several such rows, and an upsert of one, are refused before any SQL.
/// </summary>
public abstract class DefaultValuesInsertEngineTests<TEngine>(TEngine engine) : EngineTests<TEngine>(engine)
    where TEngine : Engine
{
    private Task<long> CountAsync() => Engine.ScalarAsync("SELECT COUNT(*) FROM it_tickets");

    [SkippableFact(DisplayName = "ORML-266 InsertManyAsync of three rows naming no column inserts three rows with fresh identities")]
    public async Task Several_default_rows_each_get_an_identity()
    {
        var db = Db;
        var before = await CountAsync();
        var last = await Engine.ScalarAsync("SELECT COALESCE(MAX(id), 0) FROM it_tickets");

        Assert.Equal(3, await TicketOrm.Query(db).InsertManyAsync(
            [new Row<Ticket>(), new Row<Ticket>(), new Row<Ticket>()]));

        Assert.Equal(before + 3, await CountAsync());
        Assert.Equal(3, await Engine.ScalarAsync("SELECT COUNT(*) FROM it_tickets WHERE id > " + last + " AND title = ''"));
        var next = new Ticket { Title = "after-defaults" };
        await TicketOrm.InsertAsync(db, next);
        Assert.True(next.Id > last + 2);
    }

    [SkippableFact(DisplayName = "ORML-266 rows naming only a database-clock column are still one statement of several rows")]
    public async Task Clock_only_rows_are_one_statement()
    {
        var db = Db;
        var before = await CountAsync();

        Assert.Equal(2, await TicketOrm.Query(db).InsertManyAsync(
            [new Row<Ticket>().WithNow(t => t.Title), new Row<Ticket>().WithNow(t => t.Title)]));

        Assert.Equal(before + 2, await CountAsync());
    }

    [SkippableFact(DisplayName = "ORML-266 an InsertManyAsync of no row is refused and writes nothing")]
    public async Task No_row_is_refused()
    {
        var db = Db;
        var before = await CountAsync();

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => TicketOrm.Query(db).InsertManyAsync([]));

        Assert.Equal("InsertManyAsync needs at least one row.", error.Message);
        Assert.Equal(before, await CountAsync());
    }

    [SkippableFact(DisplayName = "ORML-266 one statement of several rows naming no column, or an upsert of one, is refused and writes nothing")]
    public async Task Several_default_rows_in_one_statement_or_an_upsert_write_nothing()
    {
        var db = Db;
        var before = await CountAsync();

        Assert.Throws<InvalidOperationException>(
            () => TicketOrm.Query(db).CompileInsertMany([new Row<Ticket>(), new Row<Ticket>()]));
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => TicketOrm.Query(db).UpsertAsync(new Row<Ticket>(), [t => t.Id], OnConflict.DoNothing));

        Assert.Equal(before, await CountAsync());
    }
}

public sealed class SqliteDefaultValuesInsertTests(SqliteEngine engine) : DefaultValuesInsertEngineTests<SqliteEngine>(engine);

public sealed class PostgresDefaultValuesInsertTests(PostgresEngine engine)
    : DefaultValuesInsertEngineTests<PostgresEngine>(engine);
