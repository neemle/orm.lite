using Neemle.OrmLite.Nodes;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration;

// ORML-179 on a real database: a stored view that joins leaves to branches and filters branches with WhereIn on id
// (a column both tables have) is created and read. Before the fix the filtered column was written without its table
// and the view was refused as ambiguous (PostgreSQL 42702, SQLite "ambiguous column name").
public abstract class WhereInQualificationSuite<TDatabase>(TDatabase database) where TDatabase : Database
{
    private OrmContext Db => database.Context;

    private async Task<long[]> LeafIdsOfAsync(Func<Query<Branch>, Query<Branch>> filter)
    {
        var source = filter(new MigrationBuilder(Db.Provider).From<Branch>());
        var view = source.AsView<BranchLeaf>(c => c.Join<Leaf, Branch>((b, l) => l.BranchId == b.Id)
            .Column(v => v.Id, b => b.Id).Column<Leaf>(v => v.LeafId, l => l.Id));
        await MigrationRunner.ApplyAsync(Db.DataSource, Db.Provider, [new CreateView(view.View, view.Query)]);
        try
        {
            return (await new Query<BranchLeaf>(Db, r => new BranchLeaf(0, 0))
                .ProjectAsync([v => v.LeafId], r => Convert.ToInt64(r.GetValue(0)))).Order().ToArray();
        }
        finally
        {
            await database.ExecuteAsync("DROP VIEW branch_leaf");
        }
    }

    [SkippableFact]
    public async Task A_joined_view_filtered_by_a_WhereIn_subquery_on_a_shared_column_name_is_created_and_read()
    {
        database.RequireAvailable();

        var leafIds = await LeafIdsOfAsync(q => q.WhereIn<Leaf>(
            b => b.Id, sub => sub.Where(l => l.Label == "hot"), l => l.BranchId));

        Assert.Equal(new long[] { 1L, 3 }, leafIds);
    }

    [SkippableFact]
    public async Task A_joined_view_filtered_by_a_WhereIn_cte_on_a_shared_column_name_is_created_and_read()
    {
        database.RequireAvailable();
        var hot = QueryModel.Leaves(Db).Where(l => l.Label == "hot").AsCte("hot_leaves");

        var leafIds = await LeafIdsOfAsync(q => q.WhereIn(b => b.Id, hot, l => l.BranchId));

        Assert.Equal(new long[] { 1L, 3 }, leafIds);
    }
}

public sealed class SqliteWhereInQualificationTests(SqliteDatabase database)
    : WhereInQualificationSuite<SqliteDatabase>(database), IClassFixture<SqliteDatabase>;

public sealed class PostgresWhereInQualificationTests(PostgresDatabase database)
    : WhereInQualificationSuite<PostgresDatabase>(database), IClassFixture<PostgresDatabase>;
