// §803 FULL proposal (ORML-119/120/121, FULL pass 3, round 2); placed unchanged except mechanical fixes for QA execution.
using System.Threading.Tasks;
using Neemle.OrmLite;
using Neemle.OrmLite.Generated;
using Neemle.OrmLite.Tests.Integration.Model;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.WriteModel;

public abstract class DefaultIdentityRowP3R2Tests<TEngine>(TEngine engine)
    : EngineTests<TEngine>(engine)
    where TEngine : Engine
{
    [SkippableFact]
    public async Task A_row_using_database_defaults_receives_an_identity()
    {
        var db = Db;
        var beforeCount = await Engine.ScalarAsync(
            "SELECT COUNT(*) FROM it_tickets");
        var beforeKey = await Engine.ScalarAsync(
            "SELECT COALESCE(MAX(id), 0) FROM it_tickets");

        Assert.Equal(1, await TicketOrm.Query(db).InsertManyAsync(
            [new Row<Ticket>()]));

        Assert.Equal(beforeCount + 1, await Engine.ScalarAsync(
            "SELECT COUNT(*) FROM it_tickets"));

        var insertedKey = await Engine.ScalarAsync(
            "SELECT MAX(id) FROM it_tickets");
        Assert.True(insertedKey > beforeKey);

        var inserted = await TicketOrm.GetAsync(db, insertedKey);
        Assert.NotNull(inserted);
        Assert.Equal("", inserted!.Title);
    }
}

public sealed class SqliteDefaultIdentityRowP3R2Tests(SqliteEngine engine)
    : DefaultIdentityRowP3R2Tests<SqliteEngine>(engine);

public sealed class PostgresDefaultIdentityRowP3R2Tests(PostgresEngine engine)
    : DefaultIdentityRowP3R2Tests<PostgresEngine>(engine);
