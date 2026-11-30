using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Neemle.OrmLite.Tests.Unit.Doubles;

namespace Neemle.OrmLite.Tests.Unit;

// ORML-302: a table a view's Join condition reads (a correlated Exists) belongs to the stored view, not to the query the
// view was defined from, so the query can still be named like it. The view itself is still refused, before CREATE VIEW,
// when a name hides that table, whether the name was attached before the Join or after it.
public sealed class ViewJoinReadsTests
{
    private const string Hidden = "the common table expression loose has the name of the table loose";

    private static readonly ISqlProvider[] Providers = [PostgresProvider.Instance, SqliteProvider.Instance];

    private static OrmContext Db(ISqlProvider provider) => new(new ScriptedDataSource(), provider);

    private static ViewDefinition Define(Query<Branch> query) => query.AsView<BranchLeaf>(c => c
        .Join<Leaf, Branch>((b, l) => l.BranchId == b.Id && Neemle.OrmLite.Db.Exists<Loose>(x => x.Id == b.Id))
        .Column(v => v.Id, b => b.Id)
        .Column<Leaf>(v => v.LeafId, l => l.Id));

    [Fact]
    public void The_query_a_view_join_read_a_table_for_can_still_be_named_like_it()
    {
        foreach (var provider in Providers)
        {
            var db = Db(provider);
            var query = Model.Branches(db);

            var view = Define(query);

            var text = provider.CreateSerializer().Serialize(view.Query).Text;
            Assert.Contains("EXISTS (SELECT 1 FROM \"loose\"", text, StringComparison.Ordinal);
            var cte = query.AsCte("loose");
            Assert.StartsWith("WITH \"loose\" AS (SELECT * FROM \"branches\"", db.Query(cte).RenderSelect(), StringComparison.Ordinal);
            Assert.DoesNotContain("EXISTS", db.Query(cte).RenderSelect(), StringComparison.Ordinal);
        }
    }

    [Fact]
    public void A_name_attached_before_the_Join_still_refuses_the_view()
    {
        foreach (var provider in Providers)
        {
            var db = Db(provider);
            var query = Model.Branches(db).WhereIn(b => b.Id, Model.Branches(db).AsCte("loose"), x => x.Id);

            var error = Assert.Throws<InvalidOperationException>(() => Define(query));

            Assert.Contains(Hidden, error.Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void A_name_attached_after_the_Join_inside_the_column_lambda_still_refuses_the_view()
    {
        foreach (var provider in Providers)
        {
            var db = Db(provider);
            var query = Model.Branches(db);

            var error = Assert.Throws<InvalidOperationException>(() => query.AsView<BranchLeaf>(c =>
            {
                c.Join<Leaf, Branch>((b, l) => l.BranchId == b.Id && Neemle.OrmLite.Db.Exists<Loose>(x => x.Id == b.Id));
                query.WhereIn(b => b.Id, Model.Branches(db).AsCte("loose"), x => x.Id);
                c.Column(v => v.Id, b => b.Id).Column<Leaf>(v => v.LeafId, l => l.Id);
            }));

            Assert.Contains(Hidden, error.Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void A_join_that_reads_no_other_table_changes_nothing()
    {
        foreach (var provider in Providers)
        {
            var db = Db(provider);
            var query = Model.Branches(db);

            var view = query.AsView<BranchLeaf>(c => c.Join<Leaf, Branch>((b, l) => l.BranchId == b.Id)
                .Column(v => v.Id, b => b.Id).Column<Leaf>(v => v.LeafId, l => l.Id));

            Assert.NotNull(view);
            Assert.NotNull(query.AsCte("loose"));
            Assert.NotNull(query.AsCte("leaves"));
        }
    }
}
