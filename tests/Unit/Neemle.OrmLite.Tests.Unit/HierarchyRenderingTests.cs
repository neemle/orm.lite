using Neemle.OrmLite.Tests.Unit.Doubles;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit;

// ORML-124: AncestorsAsync and DescendantsAsync are one WITH RECURSIVE statement on the database's own recursion,
// ordered by depth then key, bounded by maxDepth; a hierarchy deeper than the bound (or a cycle) is refused.
public sealed class HierarchyRenderingTests
{
    private static string Walk(string join, int max, string filters) =>
        "WITH RECURSIVE \"orm_hierarchy\" AS (SELECT \"branches\".\"id\" AS \"orm_key\", "
        + "\"branches\".\"parent_id\" AS \"orm_parent\", 0 AS \"orm_depth\" FROM \"branches\" "
        + "WHERE \"branches\".\"id\" = @p0 UNION ALL SELECT \"branches\".\"id\" AS \"orm_key\", "
        + "\"branches\".\"parent_id\" AS \"orm_parent\", \"orm_hierarchy\".\"orm_depth\" + 1 AS \"orm_depth\" "
        + $"FROM \"branches\" JOIN \"orm_hierarchy\" ON {join} WHERE \"orm_hierarchy\".\"orm_depth\" <= {max}) "
        + "SELECT \"id\", \"parent_id\", \"name\", \"rank\", \"orm_hierarchy\".\"orm_depth\" FROM \"branches\" "
        + "JOIN \"orm_hierarchy\" ON \"branches\".\"id\" = \"orm_hierarchy\".\"orm_key\" "
        + $"WHERE (\"orm_hierarchy\".\"orm_depth\" > {max} OR {filters}) "
        + "ORDER BY \"orm_hierarchy\".\"orm_depth\" ASC, \"branches\".\"id\" ASC";

    [Fact]
    public void Descendants_walk_down_the_parent_column_in_one_recursive_statement()
    {
        var statement = Model.Branches(Model.Pg()).CompileDescendants(b => b.ParentId, 7L);

        Assert.Equal(
            Walk("\"branches\".\"parent_id\" = \"orm_hierarchy\".\"orm_key\"", 1000, "\"orm_hierarchy\".\"orm_depth\" >= 1"),
            statement.Text);
        Assert.Equal([("p0", (object?)7L)], statement.Parameters.Select(p => (p.Name, p.Value)));
    }

    [Fact]
    public void Ancestors_walk_up_and_keep_the_filters_and_the_anchor_on_request()
    {
        var statement = Model.Branches(Model.Lite()).Where(b => b.Rank > 2)
            .CompileAncestors(b => b.ParentId, 9L, includeSelf: true, maxDepth: 5);

        Assert.Equal(
            Walk("\"branches\".\"id\" = \"orm_hierarchy\".\"orm_parent\"", 5,
                "(\"rank\" > @p0 AND \"orm_hierarchy\".\"orm_depth\" >= 0)").Replace("= @p0 UNION", "= @p1 UNION"),
            statement.Text);
        Assert.Equal([("p0", (object?)2), ("p1", 9L)], statement.Parameters.Select(p => (p.Name, p.Value)));
    }

    [Fact]
    public void A_hierarchy_over_a_cte_defines_both_in_one_recursive_with()
    {
        var db = Model.Pg();
        var cte = Model.Branches(db).Where(b => b.Rank > 0).AsCte("ranked");

        var text = db.Query(cte).CompileDescendants(b => b.ParentId, 1L).Text;

        Assert.StartsWith(
            "WITH RECURSIVE \"ranked\" AS (SELECT * FROM \"branches\" WHERE \"rank\" > @p0), \"orm_hierarchy\" AS "
            + "(SELECT \"ranked\".\"id\" AS \"orm_key\"", text, StringComparison.Ordinal);
        Assert.Contains("FROM \"ranked\" WHERE \"ranked\".\"id\" = @p1 UNION ALL", text, StringComparison.Ordinal);
        Assert.Contains("FROM \"ranked\" JOIN \"orm_hierarchy\" ON \"ranked\".\"id\" = \"orm_hierarchy\".\"orm_key\"",
            text, StringComparison.Ordinal);
    }

    [Fact]
    public void Compiling_a_hierarchy_read_leaves_the_query_as_it_was()
    {
        var query = Model.Branches(Model.Pg()).Where(b => b.Rank > 1);
        var before = (query.RenderSelect(), query.BoundParameters.Count);

        query.CompileAncestors(b => b.ParentId, 3L);
        query.CompileDescendants(b => b.ParentId, 3L);

        Assert.Equal(before, (query.RenderSelect(), query.BoundParameters.Count));
    }

    [Fact]
    public void A_correlated_filter_reads_the_table_it_names()
    {
        var text = Model.Branches(Model.Pg()).WhereExists<Leaf>((b, l) => l.BranchId == b.Id)
            .CompileDescendants(b => b.ParentId, 1L).Text;

        Assert.Contains("FROM \"branches\" JOIN \"orm_hierarchy\" ON \"branches\".\"id\" = \"orm_hierarchy\".\"orm_key\" "
            + "WHERE (\"orm_hierarchy\".\"orm_depth\" > 1000 OR (EXISTS (SELECT 1 FROM \"leaves\" s0 "
            + "WHERE s0.\"branch_id\" = \"branches\".\"id\") AND", text, StringComparison.Ordinal);
    }

    // §803 FULL round 2: the walk is named orm_hierarchy, so a query that reads a table of that name is refused
    // instead of sending a statement whose walk would read itself.
    [Fact]
    public void A_query_that_reads_a_table_named_like_the_walk_is_refused()
    {
        var error = Assert.Throws<InvalidOperationException>(() => Model.Branches(Model.Pg())
            .WhereIn(b => b.Id, (Query<Walked> s) => s, x => x.Id).CompileDescendants(b => b.ParentId, 1L));

        Assert.Contains("names its walk orm_hierarchy, and this query reads a table of that name", error.Message);
    }

    // QA F-QA-6: the read listed * and named the walk's columns orm_key, orm_parent and orm_depth, so an entity mapping
    // columns of those names read the walk's values and its filters were ambiguous. The walk now takes names the entity
    // does not map, and the read lists the mapped columns.
    [Fact]
    public void An_entity_with_columns_named_like_the_walk_gets_walk_columns_of_other_names()
    {
        var text = Model.DeepBranches(Model.Pg()).Where(d => d.OrmDepth == 0)
            .CompileDescendants(d => d.ParentId, 1L).Text;
        var masked = Model.DeepBranches(Model.Pg()).Redact(d => d.OrmDepth)
            .CompileAncestors(d => d.ParentId, 6L).Text;

        Assert.Contains("SELECT \"branches\".\"id\" AS \"orm_key_1\", \"branches\".\"parent_id\" AS \"orm_parent_1\", "
            + "0 AS \"orm_depth_1\" FROM", text, StringComparison.Ordinal);
        Assert.Contains("SELECT \"id\", \"parent_id\", \"orm_depth\", \"orm_key\", \"orm_parent\", "
            + "\"orm_hierarchy\".\"orm_depth_1\" FROM \"branches\"", text, StringComparison.Ordinal);
        Assert.Contains("(\"orm_depth\" = @p0 AND \"orm_hierarchy\".\"orm_depth_1\" >= 1)", text, StringComparison.Ordinal);
        Assert.Contains("SELECT \"id\", \"parent_id\", NULL AS \"orm_depth\", \"orm_key\", \"orm_parent\", "
            + "\"orm_hierarchy\".\"orm_depth_1\" FROM \"branches\"", masked, StringComparison.Ordinal);
    }

    // QA F-QA-7: the walk's names avoided only the mapped columns, so a calculated field read as orm_depth (or as the
    // orm_depth_1 the walk moved to) shared its name with the walk's depth. The walk now avoids every name the read
    // returns, ignoring case (a mapped ORM_DEPTH), and counts on past orm_key_1.
    [Fact]
    public void The_walk_avoids_every_name_the_read_returns()
    {
        var calc = Model.CalcTrees(Model.Pg()).CompileDescendants(c => c.ParentId, 1L).Text;
        var calc2 = Model.CalcTrees2(Model.Pg()).CompileDescendants(c => c.ParentId, 1L).Text;
        var coll = Model.CollTrees(Model.Pg()).CompileDescendants(c => c.ParentId, 1L).Text;

        Assert.Contains("AS \"orm_depth\", \"orm_hierarchy\".\"orm_depth_1\" FROM \"calc_tree\"", calc, StringComparison.Ordinal);
        Assert.Contains("AS \"orm_depth_1\", \"orm_hierarchy\".\"orm_depth_2\" FROM \"calc_tree\"", calc2, StringComparison.Ordinal);
        Assert.Contains("SELECT \"coll_tree\".\"id\" AS \"orm_key_2\", \"coll_tree\".\"parent_id\" AS \"orm_parent\", "
            + "0 AS \"orm_depth_1\" FROM", coll, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_entity_with_columns_named_like_the_walk_reads_its_own_values_and_the_depth_by_position()
    {
        static System.Data.DataTable Rows(params (long Id, long Depth)[] rows)
        {
            var table = new System.Data.DataTable();
            foreach (var column in new[] { "id", "parent_id", "orm_depth", "orm_key", "orm_parent", "orm_depth_1" })
                table.Columns.Add(column, typeof(long));
            foreach (var (id, depth) in rows) table.Rows.Add(id, 1L, 0L, 999L, 1L, depth);
            return table;
        }
        var source = new ScriptedDataSource().Returns(Rows((2, 1), (3, 1))).Returns(Rows((2, 1), (4, 3)));
        var db = Model.Pg(source);

        var rows = await Model.DeepBranches(db).DescendantsAsync(d => d.ParentId, 1L);
        var deep = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Model.DeepBranches(db).DescendantsAsync(d => d.ParentId, 1L, maxDepth: 2));

        Assert.Equal([new DeepBranch(2, 1, 0, 999, 1), new DeepBranch(3, 1, 0, 999, 1)], rows);
        Assert.Contains("deeper than 2 levels", deep.Message);
    }

    [Fact]
    public void A_type_with_a_relation_loading_policy_is_refused()
    {
        var error = Assert.Throws<InvalidOperationException>(() =>
            Governance.Query(Model.Pg()).CompileDescendants(g => g.ParentId, 1L));

        Assert.Contains("without the relation-loading policy registered for Governed", error.Message);
    }

    [Fact]
    public void Paging_ordering_and_locks_are_refused_by_name()
    {
        var db = Model.Pg();

        var paged = Assert.Throws<InvalidOperationException>(() =>
            Model.Branches(db).Take(3).OrderBy(b => b.Name).CompileDescendants(b => b.ParentId, 1L));
        var locked = Assert.Throws<InvalidOperationException>(() =>
            Model.Branches(db).ForUpdate().CompileAncestors(b => b.ParentId, 1L));

        Assert.Contains("DescendantsAsync cannot honour Take, OrderBy: a hierarchy read returns the whole lineage",
            paged.Message);
        Assert.Contains("Remove the paging and the ordering; Where filters the rows it returns.", paged.Message);
        Assert.Contains("a hierarchy read takes no row lock", locked.Message);
    }

    [Fact]
    public void A_type_with_no_single_key_is_refused()
    {
        var db = Model.Pg();

        var loose = Assert.Throws<InvalidOperationException>(() => Model.Looses(db).CompileDescendants(l => l.ParentId, 1L));
        var keyless = Assert.Throws<InvalidOperationException>(() => Model.Keylesses(db).CompileAncestors(k => k.ParentId, 1L));

        Assert.Contains("Loose has no single [Key] column", loose.Message);
        Assert.Contains("Keyless has no single [Key] column", keyless.Message);
    }

    [Fact]
    public void Arguments_are_checked()
    {
        var query = Model.Branches(Model.Pg());

        Assert.Throws<ArgumentOutOfRangeException>(() => query.CompileDescendants(b => b.ParentId, 1L, maxDepth: 0));
        Assert.Throws<ArgumentNullException>(() => query.CompileDescendants(null!, 1L));
        Assert.Throws<ArgumentNullException>(() => query.CompileAncestors(b => b.ParentId, null!));
    }

    [Fact]
    public async Task The_rows_come_back_in_the_order_the_statement_gives_them()
    {
        var source = new ScriptedDataSource()
            .Returns(Model.Walk((2, 1, "b", 1), (3, 1, "c", 1), (4, 2, "d", 2)))
            .Returns(Model.Walk());
        var db = Model.Pg(source);

        var below = await Model.Branches(db).DescendantsAsync(b => b.ParentId, 1L);
        var above = await Model.Branches(db).AncestorsAsync(b => b.ParentId, 1L);

        Assert.Equal([2L, 3L, 4L], below.Select(b => b.Id));
        Assert.Empty(above);
        Assert.StartsWith("WITH RECURSIVE", source.Executed[0].Text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_row_past_the_depth_bound_is_refused_as_too_deep_or_a_cycle()
    {
        var source = new ScriptedDataSource()
            .Returns(Model.Walk((2, 1, "b", 1), (1, 2, "a", 2), (2, 1, "b", 3)))
            .Returns(Model.Walk((5, 6, "e", 1), (6, 5, "f", 2), (5, 6, "e", 3)));
        var db = Model.Pg(source);

        var down = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Model.Branches(db).DescendantsAsync(b => b.ParentId, 1L, maxDepth: 2));
        var up = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Model.Branches(db).AncestorsAsync(b => b.ParentId, 5L, maxDepth: 2));

        Assert.Contains("the descendants of the row read from branches go deeper than 2 levels, or the rows form a cycle",
            down.Message);
        Assert.Contains("the ancestors of the row read from branches", up.Message);
    }
}
