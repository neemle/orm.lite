using Xunit;

namespace Neemle.OrmLite.Tests.Integration;

// ORML-124 on a real database: the recursive read returns exactly the lineage or the subtree of the anchor, ordered
// by depth then key, never a row of a sibling branch or of another tree, and refuses a cycle at the depth bound.
public abstract class HierarchySuite<TDatabase>(TDatabase database) where TDatabase : Database
{
    private OrmContext Db => database.Context;

    private Query<Branch> Branches => QueryModel.Branches(Db);

    private static long[] Ids(IEnumerable<Branch> rows) => rows.Select(b => b.Id).ToArray();

    [SkippableFact]
    public async Task Descendants_of_a_root_come_level_by_level_then_by_key()
    {
        database.RequireAvailable();

        Assert.Equal(new long[] { 2L, 3, 4, 5, 6 }, Ids(await Branches.DescendantsAsync(b => b.ParentId, 1L)));
        Assert.Equal(new long[] { 1L, 2, 3, 4, 5, 6 }, Ids(await Branches.DescendantsAsync(b => b.ParentId, 1L, includeSelf: true)));
        Assert.Equal(new long[] { 4L, 5, 6 }, Ids(await Branches.DescendantsAsync(b => b.ParentId, 2L)));
        Assert.Equal(new long[] { 11L }, Ids(await Branches.DescendantsAsync(b => b.ParentId, 10L)));
    }

    [SkippableFact]
    public async Task Ancestors_of_a_leaf_run_nearest_first_to_the_root()
    {
        database.RequireAvailable();

        Assert.Equal(new long[] { 4L, 2, 1 }, Ids(await Branches.AncestorsAsync(b => b.ParentId, 6L)));
        Assert.Equal(new long[] { 6L, 4, 2, 1 }, Ids(await Branches.AncestorsAsync(b => b.ParentId, 6L, includeSelf: true)));
        Assert.Equal(new long[] { 1L }, Ids(await Branches.AncestorsAsync(b => b.ParentId, 3L)));
        Assert.Equal(new long[] { 10L }, Ids(await Branches.AncestorsAsync(b => b.ParentId, 11L)));
    }

    [SkippableFact]
    public async Task A_root_a_leaf_and_a_missing_anchor_have_nothing_on_the_far_side()
    {
        database.RequireAvailable();

        Assert.Empty(await Branches.AncestorsAsync(b => b.ParentId, 1L));
        Assert.Empty(await Branches.DescendantsAsync(b => b.ParentId, 6L));
        Assert.Empty(await Branches.DescendantsAsync(b => b.ParentId, 999L));
        Assert.Empty(await Branches.AncestorsAsync(b => b.ParentId, 999L, includeSelf: true));
    }

    [SkippableFact]
    public async Task Where_filters_the_rows_returned_but_not_the_walk()
    {
        database.RequireAvailable();

        Assert.Equal(new long[] { 4L, 5, 6 }, Ids(await Branches.Where(b => b.Rank >= 4).DescendantsAsync(b => b.ParentId, 1L)));
        Assert.Equal(new long[] { 1L }, Ids(await Branches.Where(b => b.Name == "root").AncestorsAsync(b => b.ParentId, 6L)));
    }

    [SkippableFact]
    public async Task The_walk_passes_a_soft_deleted_row_that_the_read_does_not_return()
    {
        database.RequireAvailable();

        Assert.Equal(new long[] { 3 },
            (await QueryModel.SoftBranches(Db).DescendantsAsync(b => b.ParentId, 1L)).Select(b => b.Id));
        Assert.Equal(new long[] { 2, 3 },
            (await QueryModel.SoftBranches(Db).IncludingDeleted().DescendantsAsync(b => b.ParentId, 1L)).Select(b => b.Id));
    }

    [SkippableFact]
    public async Task A_correlated_filter_keeps_its_meaning()
    {
        database.RequireAvailable();

        Assert.Equal(new long[] { 2, 3 },
            Ids(await Branches.WhereExists<Leaf>((b, l) => l.BranchId == b.Id).DescendantsAsync(b => b.ParentId, 1L)));
    }

    [SkippableFact]
    public async Task A_type_with_a_relation_loading_policy_is_refused()
    {
        database.RequireAvailable();

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Governance.Query(Db).AncestorsAsync(g => g.ParentId, 1L));

        Assert.Contains("without the relation-loading policy registered for Governed", error.Message);
    }

    [SkippableFact]
    public async Task A_cycle_or_a_hierarchy_deeper_than_the_bound_is_refused()
    {
        database.RequireAvailable();

        var down = await Assert.ThrowsAsync<InvalidOperationException>(() => Branches.DescendantsAsync(b => b.ParentId, 20L));
        var up = await Assert.ThrowsAsync<InvalidOperationException>(() => Branches.AncestorsAsync(b => b.ParentId, 21L, maxDepth: 10));
        var deep = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Branches.DescendantsAsync(b => b.ParentId, 1L, maxDepth: 2));

        Assert.Contains("descendants of the row read from branches go deeper than 1000 levels", down.Message);
        Assert.Contains("ancestors of the row read from branches go deeper than 10 levels", up.Message);
        Assert.Contains("deeper than 2 levels", deep.Message);
        Assert.Equal(new long[] { 2L, 3, 4, 5, 6 }, Ids(await Branches.DescendantsAsync(b => b.ParentId, 1L, maxDepth: 3)));
    }

    // A filter that drops every row of the walk does not hide a cycle: the probe row past the bound still refuses.
    [SkippableFact]
    public async Task A_cycle_is_refused_even_when_the_filter_keeps_none_of_its_rows()
    {
        database.RequireAvailable();

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Branches.Where(b => b.Name == "root").DescendantsAsync(b => b.ParentId, 20L, maxDepth: 5));

        Assert.Contains("descendants of the row read from branches go deeper than 5 levels", error.Message);
        Assert.Empty(await Branches.Where(b => b.Name == "root").DescendantsAsync(b => b.ParentId, 1L));
    }

    // §803 FULL round 2 text finding: a query reading a table named orm_hierarchy is refused before any statement.
    [SkippableFact]
    public async Task A_query_that_reads_a_table_named_like_the_walk_is_refused()
    {
        database.RequireAvailable();

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Branches.WhereIn(b => b.Id, (Query<Walked> s) => s, x => x.Id).DescendantsAsync(b => b.ParentId, 1L));

        Assert.Contains("names its walk orm_hierarchy, and this query reads a table of that name", error.Message);
    }

    // QA F-QA-6: with stored columns named like the walk's (orm_depth, orm_key, orm_parent) mapped by the entity, the read
    // returned the walk's values in their place (SQLite), failed on a cast, or found a filter or mask on them ambiguous.
    // Each read now returns the stored values, filters and masks on them work, and the bound and the cycle still refuse.
    [SkippableFact]
    public async Task An_entity_with_columns_named_like_the_walk_reads_its_own_values()
    {
        database.RequireAvailable();
        await database.ExecuteAsync("ALTER TABLE branches ADD COLUMN orm_depth integer NOT NULL DEFAULT 0");
        await database.ExecuteAsync("ALTER TABLE branches ADD COLUMN orm_key bigint NOT NULL DEFAULT 999");
        await database.ExecuteAsync("ALTER TABLE branches ADD COLUMN orm_parent bigint NOT NULL DEFAULT 1");
        try
        {
            static string Rows(IEnumerable<DeepBranch> rows) =>
                string.Join(",", rows.Select(d => $"{d.Id}:{d.OrmDepth}/{d.OrmKey}/{d.OrmParent}"));
            var deep = QueryModel.DeepBranches(Db);

            Assert.Equal("2:0/999/1,3:0/999/1,4:0/999/1,5:0/999/1,6:0/999/1",
                Rows(await deep.DescendantsAsync(d => d.ParentId, 1L)));
            Assert.Equal("4:0/999/1,2:0/999/1,1:0/999/1", Rows(await deep.AncestorsAsync(d => d.ParentId, 6L)));
            Assert.Equal("6:0/999/1,4:0/999/1,2:0/999/1,1:0/999/1",
                Rows(await deep.AncestorsAsync(d => d.ParentId, 6L, includeSelf: true)));
            Assert.Equal("2:0/999/1,3:0/999/1,4:0/999/1,5:0/999/1,6:0/999/1",
                Rows(await QueryModel.DeepBranches(Db).Where(d => d.OrmDepth == 0).DescendantsAsync(d => d.ParentId, 1L)));
            Assert.Equal("2:0/999/1,3:0/999/1,4:0/999/1,5:0/999/1,6:0/999/1",
                Rows(await QueryModel.DeepBranches(Db).Where(d => d.OrmKey == 999).DescendantsAsync(d => d.ParentId, 1L)));
            Assert.Equal("4:-1/999/1,2:-1/999/1,1:-1/999/1",
                Rows(await QueryModel.DeepBranches(Db).Redact(d => d.OrmDepth).AncestorsAsync(d => d.ParentId, 6L)));
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                QueryModel.DeepBranches(Db).DescendantsAsync(d => d.ParentId, 1L, maxDepth: 2));
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                QueryModel.DeepBranches(Db).Redact(d => d.OrmDepth).DescendantsAsync(d => d.ParentId, 20L));
        }
        finally
        {
            await database.ExecuteAsync("ALTER TABLE branches DROP COLUMN orm_depth");
            await database.ExecuteAsync("ALTER TABLE branches DROP COLUMN orm_key");
            await database.ExecuteAsync("ALTER TABLE branches DROP COLUMN orm_parent");
        }
    }

    // QA F-QA-7 (E6, E6b): a calculated field read under the walk's depth name made SQLite return the walk's depth in
    // its place (1, 1, 2, 2, 3 instead of node2..node6). A mapped ORM_DEPTH (QA M2) and mapped orm_key and orm_key_1
    // (QA M3) are the case and the counting the walk's names must handle too.
    [SkippableFact]
    public async Task The_walk_avoids_every_name_the_read_returns()
    {
        database.RequireAvailable();
        const string Tree = "(1, NULL, 'NODE1'), (2, 1, 'NODE2'), (3, 1, 'NODE3'), (4, 2, 'NODE4'), (5, 2, 'NODE5'), (6, 4, 'NODE6')";
        await database.ExecuteAsync("CREATE TABLE calc_tree (id bigint PRIMARY KEY, parent_id bigint NULL, "
            + "orm_depth bigint NOT NULL DEFAULT 9, name text NOT NULL)");
        await database.ExecuteAsync("CREATE TABLE coll_tree (id bigint PRIMARY KEY, parent_id bigint NULL, name text NOT NULL, "
            + "orm_key bigint NOT NULL DEFAULT 999, orm_key_1 bigint NOT NULL DEFAULT 998, \"ORM_DEPTH\" bigint NOT NULL DEFAULT 7)");
        try
        {
            await database.ExecuteAsync("INSERT INTO calc_tree (id, parent_id, name) VALUES " + Tree);
            await database.ExecuteAsync("INSERT INTO coll_tree (id, parent_id, name) VALUES " + Tree);

            Assert.Equal("2:node2,3:node3,4:node4,5:node5,6:node6", string.Join(",",
                (await QueryModel.CalcTrees(Db).DescendantsAsync(c => c.ParentId, 1L)).Select(c => $"{c.Id}:{c.Low}")));
            Assert.Equal("6:node6,4:node4,2:node2,1:node1", string.Join(",",
                (await QueryModel.CalcTrees(Db).AncestorsAsync(c => c.ParentId, 6L, includeSelf: true)).Select(c => $"{c.Id}:{c.Low}")));
            Assert.Equal("2:9:node2,3:9:node3,4:9:node4,5:9:node5,6:9:node6", string.Join(",",
                (await QueryModel.CalcTrees2(Db).DescendantsAsync(c => c.ParentId, 1L)).Select(c => $"{c.Id}:{c.OrmDepth}:{c.Low}")));
            Assert.Equal("2:999/998/7,3:999/998/7,4:999/998/7,5:999/998/7,6:999/998/7", string.Join(",",
                (await QueryModel.CollTrees(Db).DescendantsAsync(c => c.ParentId, 1L)).Select(c => $"{c.Id}:{c.K}/{c.K1}/{c.D}")));
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                QueryModel.CalcTrees2(Db).DescendantsAsync(c => c.ParentId, 1L, maxDepth: 2));
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                QueryModel.CollTrees(Db).DescendantsAsync(c => c.ParentId, 1L, maxDepth: 2));
        }
        finally
        {
            await database.ExecuteAsync("DROP TABLE calc_tree");
            await database.ExecuteAsync("DROP TABLE coll_tree");
        }
    }

    // §803 provenance: ORML-124 FULL round 2 (reviewer-authored; placed unchanged).
    [SkippableFact]
    public async Task Stored_depth_column_cannot_disable_the_hierarchy_bound()
    {
        database.RequireAvailable();
        await database.ExecuteAsync(
            "ALTER TABLE branches ADD COLUMN orm_depth integer NOT NULL DEFAULT 0");
        try
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                Branches.DescendantsAsync(b => b.ParentId, 1L, maxDepth: 2));
        }
        finally
        {
            await database.ExecuteAsync(
                "ALTER TABLE branches DROP COLUMN orm_depth");
        }
    }

    [SkippableFact]
    public async Task A_hierarchy_over_a_cte_walks_only_the_named_rows()
    {
        database.RequireAvailable();
        var cte = Branches.Where(b => b.Rank <= 4).AsCte("shallow");

        Assert.Equal(new long[] { 2L, 3, 4 }, Ids(await Db.Query(cte).DescendantsAsync(b => b.ParentId, 1L)));
    }

    [SkippableFact]
    public async Task The_compiled_statement_is_the_one_that_runs()
    {
        database.RequireAvailable();
        var compiled = Branches.CompileAncestors(b => b.ParentId, 6L);
        var walked = Branches.CompileDescendants(b => b.ParentId, 2L, includeSelf: true);

        Assert.Equal(new long[] { 4L, 2, 1 }, await RawIdsAsync(compiled));
        Assert.Equal(new long[] { 2L, 4, 5, 6 }, await RawIdsAsync(walked));
    }

    private async Task<long[]> RawIdsAsync(Statement statement)
    {
        await using var connection = await Db.DataSource.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = statement.Text;
        foreach (var p in statement.Parameters) command.AddParam(p.Name, p.Value);
        await using var reader = await command.ExecuteReaderAsync();
        var ids = new List<long>();
        while (await reader.ReadAsync()) ids.Add(Convert.ToInt64(reader.GetValue(reader.GetOrdinal("id"))));
        return [.. ids];
    }

    [SkippableFact]
    public async Task Paging_locks_and_types_without_a_key_are_refused_before_any_statement()
    {
        database.RequireAvailable();

        var paged = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Branches.Take(2).DescendantsAsync(b => b.ParentId, 1L));
        var locked = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Branches.ForUpdate().AncestorsAsync(b => b.ParentId, 6L));
        Assert.Contains("Loose has no single [Key] column", (await Assert.ThrowsAsync<InvalidOperationException>(() =>
            QueryModel.Looses(Db).DescendantsAsync(l => l.ParentId, 1L))).Message);
        Assert.Contains("Keyless has no single [Key] column", (await Assert.ThrowsAsync<InvalidOperationException>(() =>
            QueryModel.Keylesses(Db).AncestorsAsync(k => k.ParentId, 1L))).Message);
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => Branches.DescendantsAsync(b => b.ParentId, 1L, maxDepth: 0));

        Assert.Contains("a hierarchy read returns the whole lineage or subtree", paged.Message);
        Assert.Contains("a hierarchy read takes no row lock", locked.Message);
    }
}

public sealed class SqliteHierarchyTests(SqliteDatabase database)
    : HierarchySuite<SqliteDatabase>(database), IClassFixture<SqliteDatabase>;

public sealed class PostgresHierarchyTests(PostgresDatabase database)
    : HierarchySuite<PostgresDatabase>(database), IClassFixture<PostgresDatabase>;
