using Neemle.OrmLite.Generated;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Tests.Integration.WriteModel;

namespace Neemle.OrmLite.Tests.Integration.RunStatement;

/// <summary>
/// ORML-290: the unit of work that an orphan replacement attaches is built with the data source of its context, as the
/// unit of BeginAsync is, so a replacement that begins on a real engine starts and finishes without a statement.
/// </summary>
public abstract class RunStatementOrphanTests<TEngine>(TEngine engine) : EngineTests<TEngine>(engine)
    where TEngine : Engine
{
    [SkippableFact(DisplayName = "ORML-290 an orphan replacement begins on a real engine over a unit of work that keeps its context's data source")]
    public async Task An_orphan_replacement_begins_and_ends()
    {
        var db = Db;
        await RunOrphanOwnerOrm.InsertAsync(db, new RunOrphanOwner { Id = 1 });
        var relation = OrphanCollections.Relation<RunOrphanOwner, RunOrphanDoc, long, long>("Docs");

        await using (await OrphanCollections.BeginAsync(
            db, relation, 1L, new OrphanOptions(new OrphanLimits(10, 10, 10, 10, 100), OrphanMode.Delete)))
        {
        }

        Assert.Equal(0L, await db.ScalarAsync<long>(new Select([new Call(Fn.Count, [new Star()])], new TableRef("rs_orphan_docs"))));
    }
}

public sealed class SqliteRunStatementOrphanTests(SqliteEngine engine) : RunStatementOrphanTests<SqliteEngine>(engine);

public sealed class PostgresRunStatementOrphanTests(PostgresEngine engine) : RunStatementOrphanTests<PostgresEngine>(engine);
