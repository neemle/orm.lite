using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit;

// ORML-179: the column a WhereIn tests is written with its owning table in a stored view, as the columns of Where are,
// so a view that joins a table with a same-named column (branches.id and leaves.id) is not ambiguous. A query that is not
// a view definition renders as before.
public sealed class WhereInQualificationTests
{
    private static readonly ISqlProvider[] Providers = [PostgresProvider.Instance, SqliteProvider.Instance];

    private static ViewDefinition JoinedView(ISqlProvider provider, Func<Query<Branch>, Query<Branch>> filter) =>
        filter(new MigrationBuilder(provider).From<Branch>()).AsView<BranchLeaf>(c => c
            .Join<Leaf, Branch>((b, l) => l.BranchId == b.Id)
            .Column(v => v.Id, b => b.Id)
            .Column<Leaf>(v => v.LeafId, l => l.Id));

    private static string Text(ISqlProvider provider, ViewDefinition view) =>
        provider.CreateSerializer().Serialize(view.Query).Text;

    [Fact]
    public void A_subquery_WhereIn_in_a_joined_view_names_its_table()
    {
        foreach (var provider in Providers)
        {
            var text = Text(provider, JoinedView(provider, q => q.WhereIn<Leaf>(
                b => b.Id, sub => sub.Where(l => l.Label == "hot"), l => l.BranchId)));

            Assert.Contains("WHERE \"branches\".\"id\" IN (SELECT \"branch_id\" FROM \"leaves\"", text, StringComparison.Ordinal);
            Assert.DoesNotContain(" \"id\" IN (", text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void A_cte_WhereIn_in_a_joined_view_names_its_table()
    {
        foreach (var provider in Providers)
        {
            var db = new OrmContext(new Doubles.ScriptedDataSource(), provider);
            var hot = Model.Branches(db).Where(b => b.Rank == 2).AsCte("hot");

            var text = Text(provider, JoinedView(provider, q => q.WhereIn(b => b.Id, hot, x => x.Id)));

            Assert.StartsWith("WITH \"hot\" AS", text, StringComparison.Ordinal);
            Assert.Contains("WHERE \"branches\".\"id\" IN (SELECT \"id\" FROM \"hot\")", text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void The_same_cte_overload_with_one_column_names_its_table()
    {
        foreach (var provider in Providers)
        {
            var db = new OrmContext(new Doubles.ScriptedDataSource(), provider);
            var hot = Model.Branches(db).Where(b => b.Rank == 2).AsCte("hot");

            var text = Text(provider, JoinedView(provider, q => q.WhereIn(b => b.Id, hot)));

            Assert.Contains("WHERE \"branches\".\"id\" IN (SELECT \"id\" FROM \"hot\")", text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void A_query_that_is_not_a_view_definition_renders_its_WhereIn_as_before()
    {
        foreach (var provider in Providers)
        {
            var db = new OrmContext(new Doubles.ScriptedDataSource(), provider);
            var hot = Model.Branches(db).Where(b => b.Rank == 2).AsCte("hot");

            var plain = Model.Branches(db).WhereIn<Leaf>(b => b.Id, sub => sub.Where(l => l.Label == "hot"), l => l.BranchId)
                .RenderSelect();
            var named = Model.Branches(db).WhereIn(b => b.Id, hot, x => x.Id).RenderSelect();

            Assert.Contains("WHERE \"id\" IN (SELECT \"branch_id\" FROM \"leaves\"", plain, StringComparison.Ordinal);
            Assert.EndsWith("WHERE \"id\" IN (SELECT \"id\" FROM \"hot\")", named, StringComparison.Ordinal);
        }
    }
}
