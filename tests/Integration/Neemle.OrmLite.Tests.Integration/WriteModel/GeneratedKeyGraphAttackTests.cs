// §803 FULL proposal (ORML-119/120/121/127, FULL, round 1); placed unchanged except mechanical fixes for QA execution.
using System.Threading.Tasks;
using Neemle.OrmLite;
using Neemle.OrmLite.Tests.Integration.Model;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.WriteModel;

public sealed class GeneratedKeyGraphAttackTests(SqliteEngine engine)
    : IClassFixture<SqliteEngine>
{
    // QA r2 mechanical fix: a direct SaveAsync<Ticket> is ORMLITE043 by design; a type parameter reaches the runtime.
    private static Task<GraphSaveResult> Save<T>(OrmContext db, GraphSaveRequest<T> r) where T : class =>
        GraphSave.SaveAsync(db, r);

    [Fact]
    public async Task Generated_key_graph_insert_must_be_refused()
    {
        var ticket = new Ticket { Title = "graph-generated-key" };
        var plan = new GraphSavePlan(
            GraphSaveIntents.Empty,
            GraphSavePermissions.None,
            new GraphSaveLimits(
                new GraphSaveTraversalLimits(1, 1, 1),
                new GraphSaveWorkLimits(1, 1, 1)));

        var error = await Record.ExceptionAsync(async () =>
        {
            await Save(engine.Db, new GraphSaveRequest<Ticket>(ticket, GraphSaveIntent.Insert, plan));
        });

        Assert.Equal(0L, await engine.ScalarAsync(
            "SELECT COUNT(*) FROM it_tickets " +
            "WHERE title = 'graph-generated-key'"));
        Assert.NotNull(error);
    }
}
