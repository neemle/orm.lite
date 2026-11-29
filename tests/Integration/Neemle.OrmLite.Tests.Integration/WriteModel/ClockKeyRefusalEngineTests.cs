using Neemle.OrmLite.Generated;
using Neemle.OrmLite.Tests.Integration.Model;

namespace Neemle.OrmLite.Tests.Integration.WriteModel;

/// <summary>
/// ORML-265 (fresh §803 pass 3 round 2 P3R2-F2) on a real engine: WithNow on the database-generated key of an
/// InsertManyAsync or UpsertAsync row is refused by the ORML-252 refusal before any SQL, so nothing is written.
/// </summary>
public abstract class ClockKeyRefusalEngineTests<TEngine>(TEngine engine) : EngineTests<TEngine>(engine)
    where TEngine : Engine
{
    [SkippableFact(DisplayName = "ORML-265 an InsertManyAsync or UpsertAsync row with WithNow on the generated key is refused and writes nothing")]
    public async Task A_clock_on_the_key_writes_nothing()
    {
        var db = Db;
        var title = "clock-" + Guid.NewGuid().ToString("N");

        var bulk = await Assert.ThrowsAsync<ArgumentException>(() => TicketOrm.Query(db).InsertManyAsync([
            new Row<Ticket>().With(t => t.Title, title).WithNow(t => t.Id),
        ]));
        var upsert = await Assert.ThrowsAsync<ArgumentException>(() => TicketOrm.Query(db).UpsertAsync(
            new Row<Ticket>().With(t => t.Title, title).WithNow(t => t.Id), [t => t.Id], OnConflict.DoNothing));

        Assert.StartsWith("\"id\" is the database-generated key of Ticket", bulk.Message, StringComparison.Ordinal);
        Assert.Equal("rows", bulk.ParamName);
        Assert.Equal("row", upsert.ParamName);
        Assert.Equal(0, await Engine.ScalarAsync("SELECT COUNT(*) FROM it_tickets WHERE title = '" + title + "'"));
    }
}

public sealed class SqliteClockKeyRefusalTests(SqliteEngine engine) : ClockKeyRefusalEngineTests<SqliteEngine>(engine);

public sealed class PostgresClockKeyRefusalTests(PostgresEngine engine) : ClockKeyRefusalEngineTests<PostgresEngine>(engine);
