using Neemle.OrmLite.Nodes;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration;

// ORML-302 on a real database: a stored view whose Join condition holds a correlated Exists over the table loose is
// created and read, and the query the view was defined from is then named loose and read as a common table expression.
// Before the fix the name was refused as hiding a table the query itself does not read.
public abstract class ViewJoinReadsSuite<TDatabase>(TDatabase database) where TDatabase : Database
{
    private OrmContext Db => database.Context;

    [SkippableFact]
    public async Task A_view_join_read_stays_with_the_view_and_the_query_can_be_named_like_it()
    {
        database.RequireAvailable();
        await database.ExecuteAsync("INSERT INTO loose (id, parent_id) VALUES (2, NULL), (3, NULL)");
        var query = QueryModel.Branches(Db);
        var view = query.AsView<BranchLeaf>(c => c
            .Join<Leaf, Branch>((b, l) => l.BranchId == b.Id && Neemle.OrmLite.Db.Exists<Loose>(x => x.Id == b.Id))
            .Column(v => v.Id, b => b.Id).Column<Leaf>(v => v.LeafId, l => l.Id));
        await MigrationRunner.ApplyAsync(Db.DataSource, Db.Provider, [new CreateView(view.View, view.Query)]);
        try
        {
            // The view reads loose: only branches 2 and 3 have a row there, and they carry the leaves 1 and 2.
            Assert.Equal(new long[] { 1L, 2 }, (await new Query<BranchLeaf>(Db, r => new BranchLeaf(0, 0))
                .ProjectAsync([v => v.LeafId], r => Convert.ToInt64(r.GetValue(0)))).Order().ToArray());

            var named = query.AsCte("loose");

            Assert.Equal(10, (await Db.Query(named).ToListAsync()).Count);
        }
        finally
        {
            await database.ExecuteAsync("DROP VIEW branch_leaf");
        }
    }
}

public sealed class SqliteViewJoinReadsTests(SqliteDatabase database)
    : ViewJoinReadsSuite<SqliteDatabase>(database), IClassFixture<SqliteDatabase>;

public sealed class PostgresViewJoinReadsTests(PostgresDatabase database)
    : ViewJoinReadsSuite<PostgresDatabase>(database), IClassFixture<PostgresDatabase>;
