using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration;

// ORML-115 on a real database: a named read composes with ordinary reads as one WITH statement, and its parameters
// and the reader's bind to the right values (a wrong slot would return different rows, not fail).
public abstract class CteSuite<TDatabase>(TDatabase database) where TDatabase : Database
{
    private OrmContext Db => database.Context;

    private static long[] Ids(IEnumerable<Branch> rows) => rows.Select(b => b.Id).ToArray();

    [SkippableFact]
    public async Task A_query_over_a_cte_filters_the_named_rows()
    {
        database.RequireAvailable();
        var cte = QueryModel.Branches(Db).Where(b => b.Rank > 1).AsCte("top");

        var rows = await Db.Query(cte).Where(b => b.Name != "right").OrderBy(b => b.Id).ToListAsync();

        Assert.Equal(new long[] { 2L, 4, 5, 6, 11 }, Ids(rows));
    }

    [SkippableFact]
    public async Task WhereIn_over_a_cte_joins_by_membership_with_parameters_on_both_sides()
    {
        database.RequireAvailable();
        var hot = QueryModel.Leaves(Db).Where(l => l.Label == "hot").AsCte("hot_leaves");

        var rows = await QueryModel.Branches(Db).Where(b => b.Name != "second.a").WhereIn(b => b.Id, hot, l => l.BranchId)
            .ToListAsync();

        Assert.Equal(new long[] { 2L }, Ids(rows));
    }

    [SkippableFact]
    public async Task Two_ctes_read_by_one_statement_keep_their_parameters_apart()
    {
        database.RequireAvailable();
        var ranked = QueryModel.Branches(Db).Where(b => b.Rank >= 2).AsCte("ranked");
        var named = QueryModel.Branches(Db).Where(b => b.Name == "left" || b.Name == "left.a" || b.Name == "second.a")
            .AsCte("named");

        var rows = await Db.Query(ranked).Where(b => b.Rank <= 5).WhereIn(b => b.Id, named).OrderBy(b => b.Id)
            .ToListAsync();

        Assert.Equal(new long[] { 2L, 4, 11 }, Ids(rows));
    }

    [SkippableFact]
    public async Task A_cte_over_another_cte_and_the_same_cte_twice_read_the_intended_rows()
    {
        database.RequireAvailable();
        var ranked = QueryModel.Branches(Db).Where(b => b.Rank > 1).AsCte("ranked");
        var low = Db.Query(ranked).Where(b => b.Rank < 5).AsCte("low");

        var nested = await Db.Query(low).Where(b => b.Name != "left").OrderBy(b => b.Id).ToListAsync();
        var twice = await Db.Query(ranked).WhereIn(b => b.ParentId, ranked, b => b.Id).OrderBy(b => b.Id).ToListAsync();

        Assert.Equal(new long[] { 3L, 4, 11 }, Ids(nested));
        Assert.Equal(new long[] { 4L, 5, 6 }, Ids(twice));
    }

    [SkippableFact]
    public async Task A_cte_inside_a_WhereIn_subquery_binds_after_the_outer_query()
    {
        database.RequireAvailable();
        var hot = QueryModel.Leaves(Db).Where(l => l.Label == "hot").AsCte("hot_leaves");

        var leaves = await QueryModel.Leaves(Db).Where(l => l.Label != "cold")
            .WhereIn(l => l.BranchId, (Query<Branch> sub) => sub.Where(b => b.Rank == 2).WhereIn(b => b.Id, hot, l => l.BranchId),
                b => b.Id)
            .OrderBy(l => l.Id).ToListAsync();

        Assert.Equal(new long[] { 1L, 3 }, leaves.Select(l => l.Id));
    }

    [SkippableFact]
    public async Task An_array_parameter_inside_a_cte_binds_its_own_values()
    {
        database.RequireAvailable();
        long[] picked = [4, 5, 6];
        var cte = QueryModel.Branches(Db).Where(b => Neemle.OrmLite.Db.AnyOf(b.Id, picked)).AsCte("picked");

        long?[] parents = [2, 4];
        var rows = await QueryModel.Branches(Db).Where(b => Neemle.OrmLite.Db.AnyOf(b.ParentId, parents)).WhereIn(b => b.Id, cte)
            .OrderBy(b => b.Id).ToListAsync();

        Assert.Equal(new long[] { 4L, 5, 6 }, Ids(rows));
    }

    [SkippableFact]
    public async Task Every_read_terminal_runs_over_the_cte()
    {
        database.RequireAvailable();
        var cte = QueryModel.Branches(Db).Where(b => b.Rank >= 4).AsCte("deep");

        Assert.Equal(3, await Db.Query(cte).CountAsync());
        Assert.True(await Db.Query(cte).AnyAsync());
        Assert.False(await Db.Query(cte).Where(b => b.Rank > 100).AnyAsync());
        Assert.Equal(15, await Db.Query(cte).SumAsync(b => b.Rank));
        Assert.Equal(3L, Convert.ToInt64((await Db.Query(cte).AggregateCount().AggregatesAsync())[0]));
        Assert.Equal(new[] { "left.a", "left.a.x", "left.b" },
            (await Db.Query(cte).OrderBy(b => b.Name).ProjectAsync([b => b.Name], r => r.GetString(0))).ToArray());
        Assert.Equal("left.a.x", await Db.Query(cte).Where(b => b.Id == 6).ScalarAsync<string>(b => b.Name));
        Assert.Equal(5L, (await Db.Query(cte).Where(b => b.Id == 5).FirstOrDefaultAsync())!.Id);
        var grouping = Db.Query(cte).GroupBy(b => b.ParentId);
        var count = grouping.Count();
        var groups = await grouping.OrderByKey().ToListAsync();
        Assert.Equal(new[] { (2L, 2L), (4L, 1L) }, groups.Select(g => (g.Key!.Value, g.Get(count))).ToArray());
    }

    [SkippableFact]
    public async Task A_write_over_a_cte_is_refused_and_changes_nothing()
    {
        database.RequireAvailable();
        var cte = QueryModel.Branches(Db).Where(b => b.Rank > 1).AsCte("top");

        var errors = new[]
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => Db.Query(cte).Where(b => b.Id == 2).DeleteAsync()),
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                QueryModel.Branches(Db).WhereIn(b => b.Id, cte).Set(b => b.Name, "gone").UpdateAsync()),
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                Db.Query(cte).InsertManyAsync([new Row<Branch>().With(b => b.Id, 99L)])),
        };

        Assert.All(errors, e => Assert.Contains("only reads", e.Message));

        Assert.Equal(QueryModel.Forest.Length, await QueryModel.Branches(Db).CountAsync());
        Assert.Equal(0, await QueryModel.Branches(Db).Where(b => b.Name == "absent").Set(b => b.Name, "gone").UpdateAsync());
    }

    [SkippableFact]
    public async Task Locks_masks_and_table_names_that_a_cte_cannot_honour_are_refused()
    {
        database.RequireAvailable();
        var cte = QueryModel.Branches(Db).AsCte("everything");

        var locks = new[]
        {
            Assert.Throws<InvalidOperationException>(() => Db.Query(cte).ForUpdate()),
            Assert.Throws<InvalidOperationException>(() => Db.Query(cte).ForUpdate(LockWait.Wait)),
            Assert.Throws<InvalidOperationException>(() => Db.Query(cte).ForNoKeyUpdate()),
            Assert.Throws<InvalidOperationException>(() => Db.Query(cte).ForNoKeyUpdate(LockWait.Wait)),
        };
        Assert.All(locks, e => Assert.Contains("takes no row lock", e.Message));
        Assert.Contains("would hide the table it reads",
            Assert.Throws<ArgumentException>(() => QueryModel.Branches(Db).AsCte("BRANCHES")).Message);
        Assert.Contains("cannot be named",
            Assert.Throws<InvalidOperationException>(() => QueryModel.Branches(Db).Redact(b => b.Name).AsCte("masked")).Message);
        Assert.Equal(new long[] { 3 }, (await QueryModel.Branches(Db).Where(b => b.Id == 3).WhereIn(b => b.Id, cte).ForUpdate()
            .ToListAsync()).Select(b => b.Id));
    }

    // QA F-QA-1: a named read called like the table of the query that filters by it would hide that table and
    // return wrong rows ([] instead of 2, 11); it is refused, and under another name the same read is right.
    [SkippableFact]
    public async Task A_cte_named_like_the_table_that_filters_by_it_is_refused()
    {
        database.RequireAvailable();
        var shadow = QueryModel.Leaves(Db).Where(l => l.Label == "hot").AsCte("branches");
        var hot = QueryModel.Leaves(Db).Where(l => l.Label == "hot").AsCte("hot");

        var error = Assert.Throws<InvalidOperationException>(() =>
            QueryModel.Branches(Db).WhereIn(b => b.Id, shadow, l => l.BranchId));

        Assert.Contains("has the name of the table branches", error.Message);
        Assert.Equal(new long[] { 2L, 11 }, (await QueryModel.Branches(Db).WhereIn(b => b.Id, hot, l => l.BranchId)
            .ProjectAsync([b => b.Id], r => Convert.ToInt64(r.GetValue(0)))).Order().ToArray());
        Assert.Equal(new long[] { 2L, 11 },
            (await Db.Query(shadow).ToListAsync()).Select(l => l.BranchId).Order().ToArray());
    }

    // QA F-QA-2: a name equal to a table read anywhere else in the statement made that read return the named rows
    // (QA probes P1, P2, P3, P4, P8 returned wrong rows on both providers). Each is refused before any statement; the
    // same reads under names that hide nothing return the true rows.
    [SkippableFact]
    public async Task A_cte_named_like_a_table_read_anywhere_in_the_statement_is_refused()
    {
        database.RequireAvailable();
        var leavesCte = QueryModel.Branches(Db).Where(b => b.Rank == 2).AsCte("leaves");
        var looseCte = QueryModel.Branches(Db).Where(b => b.Rank == 2).AsCte("loose");
        var allLoose = QueryModel.Looses(Db).AsCte("all_loose");
        string Hides(Func<object> compose) => Assert.Throws<InvalidOperationException>(compose).Message;

        Assert.Contains("has the name of the table leaves", Hides(() => QueryModel.Branches(Db)
            .WhereIn(b => b.Rank, leavesCte, x => x.Rank).WhereIn(b => b.Id, (Query<Leaf> sub) => sub, l => l.Id))); // P1
        Assert.Contains("has the name of the table leaves", Hides(() => QueryModel.Branches(Db)
            .WhereIn(b => b.Id, (Query<Leaf> sub) => sub, l => l.Id).WhereIn(b => b.Rank, leavesCte, x => x.Rank))); // P1b
        Assert.Contains("has the name of the table loose", Hides(() => QueryModel.Branches(Db)
            .WhereIn(b => b.Id, looseCte, x => x.Id).WhereIn(b => b.Id, allLoose, x => x.Id)));                   // P2
        Assert.Contains("has the name of the table loose", Hides(() => QueryModel.Branches(Db)
            .WhereIn(b => b.Id, allLoose, x => x.Id).WhereIn(b => b.Id, looseCte, x => x.Id)));                    // P2b
        Assert.Contains("has the name of the table loose", Hides(() => Db.Query(looseCte)
            .WhereIn(b => b.Id, (Query<Loose> sub) => sub, x => x.Id)));                                           // P3
        var p4 = await Assert.ThrowsAsync<InvalidOperationException>(() => QueryModel.Branches(Db)
            .WhereIn(b => b.Id, allLoose, x => x.Id).WhereIn(b => b.Id, looseCte, x => x.Id)
            .DescendantsAsync(b => b.ParentId, 1L));                                                               // P4
        Assert.Contains("has the name of the table loose", p4.Message);
        Assert.Contains("has the name of the table loose", Hides(() => QueryModel.Branches(Db)
            .WhereIn(b => b.Id, (Query<Loose> sub) => sub, x => x.Id)
            .WhereIn(b => b.Id, QueryModel.Branches(Db).AsCte("LOOSE"), x => x.Id)));                                   // P8
        Assert.Contains("has the name of the table branches", Hides(() => QueryModel.Branches(Db)
            .WhereIn(b => b.Id, QueryModel.Leaves(Db).AsCte("BRANCHES"), l => l.BranchId)));                            // case variant
        Assert.Contains("has the name of the table leaves", Hides(() => QueryModel.Branches(Db)
            .WhereIn(b => b.Id, leavesCte, x => x.Id).WhereExists<Leaf>((b, l) => l.BranchId == b.Id)));
        Assert.Contains("has the name of the table leaves", Hides(() => QueryModel.Branches(Db)
            .WhereExists<Leaf>((b, l) => l.BranchId == b.Id).WhereIn(b => b.Id, leavesCte, x => x.Id)));

        var rankTwo = QueryModel.Branches(Db).Where(b => b.Rank == 2).AsCte("rank_two");
        Assert.Equal(new long[] { 2L }, (await QueryModel.Branches(Db).WhereIn(b => b.Rank, rankTwo, x => x.Rank)
            .WhereIn(b => b.Id, (Query<Leaf> sub) => sub, l => l.Id)
            .ProjectAsync([b => b.Id], r => Convert.ToInt64(r.GetValue(0)))).Order().ToArray());
        Assert.Empty(await QueryModel.Branches(Db).WhereIn(b => b.Id, rankTwo, x => x.Id)
            .WhereIn(b => b.Id, (Query<Loose> sub) => sub, x => x.Id).ToListAsync());
    }

    // QA P5, P6, P7: the walk's own name, two names that differ only by case and a name the definition itself reads
    // raised provider errors or read the wrong rows; each is refused by name before any statement.
    [SkippableFact]
    public async Task Reserved_case_variant_and_self_read_names_are_refused()
    {
        database.RequireAvailable();
        var top = QueryModel.Branches(Db).Where(b => b.Rank == 2).AsCte("top");
        var query = QueryModel.Branches(Db).WhereIn(b => b.Id, (Query<Leaf> sub) => sub, l => l.BranchId);
        var hiding = QueryModel.Branches(Db).WhereIn(b => b.Id, QueryModel.Looses(Db).AsCte("reads_loose"), x => x.Id)
            .AsCte("leaves");

        Assert.Contains("is the name the tree reads", Assert.Throws<ArgumentException>(() =>
            QueryModel.Branches(Db).Where(b => b.Rank == 2).AsCte("orm_hierarchy")).Message);                            // P5
        Assert.Contains("two different common table expressions are named top and Top",
            Assert.Throws<InvalidOperationException>(() => QueryModel.Branches(Db).WhereIn(b => b.Id, top, x => x.Id)
                .WhereIn(b => b.Id, QueryModel.Branches(Db).Where(b => b.Rank >= 2).AsCte("Top"), x => x.Id)).Message); // P6
        Assert.Contains("would hide the table it reads", Assert.Throws<ArgumentException>(() =>
            QueryModel.Branches(Db).WhereIn(b => b.Id, (Query<Leaf> sub) => sub, l => l.BranchId).AsCte("leaves")).Message); // P7
        Assert.Contains("would hide the table it reads",
            Assert.Throws<ArgumentException>(() => Db.Query(top).AsCte("TOP")).Message);
        Assert.Throws<InvalidOperationException>(() => query.WhereIn(b => b.Id, hiding, x => x.Id));
        Assert.Equal(new long[] { 2L, 3, 11 }, (await query.ToListAsync()).Select(b => b.Id).Order().ToArray());
        // The refused definition read loose; that read did not stay on the query, so a name loose is still admitted
        // (QA MF10: an attach checked without its probe copy would leave the read behind and refuse this).
        var looseNamed = QueryModel.Branches(Db).Where(b => b.Rank == 2).AsCte("loose");
        Assert.Equal(new long[] { 2L, 11 }, (await query.WhereIn(b => b.Id, looseNamed, x => x.Id).ToListAsync())
            .Select(b => b.Id).Order().ToArray());
    }

    // QA F-QA-3 (N1): a view defined from a query with a CTE named leaves joined the CTE rows instead of the table
    // leaves. Refused before CREATE VIEW; under a harmless name the stored view joins the real leaves.
    [SkippableFact]
    public async Task A_view_join_of_a_table_a_cte_name_hides_is_refused_before_create_view()
    {
        database.RequireAvailable();
        var hiding = new MigrationBuilder(Db.Provider).From<Branch>()
            .WhereIn(b => b.Rank, QueryModel.SoftBranches(Db).AsCte("leaves"), x => x.ParentId);
        var query = new MigrationBuilder(Db.Provider).From<Branch>()
            .WhereIn(b => b.Rank, QueryModel.Branches(Db).Where(b => b.Rank == 2).AsCte("rank_two"), x => x.Rank);

        var error = Assert.Throws<InvalidOperationException>(() => hiding.AsView<BranchLeaf>(c => c
            .Join<Leaf, Branch>((b, l) => l.BranchId == b.Id).Column(v => v.Id, b => b.Id)
            .Column<Leaf>(v => v.LeafId, l => l.Id)));
        var view = query.AsView<BranchLeaf>(c => c.Join<Leaf, Branch>((b, l) => l.BranchId == b.Id)
            .Column(v => v.Id, b => b.Id).Column<Leaf>(v => v.LeafId, l => l.Id));

        Assert.Contains("the common table expression leaves has the name of the table leaves", error.Message);
        await MigrationRunner.ApplyAsync(Db.DataSource, Db.Provider, [new CreateView(view.View, view.Query)]);
        // Checking the Join recorded no read of leaves on the query (QA MR3), so the name leaves is still free for it.
        Assert.Contains("\"leaves\" AS", query.WhereIn(b => b.Rank,
            QueryModel.Branches(Db).Where(b => b.Rank == 2).AsCte("leaves"), x => x.Rank).RenderSelect(),
            StringComparison.Ordinal);
        try
        {
            Assert.Equal(new long[] { 1L, 3 }, (await new Query<BranchLeaf>(Db, r => new BranchLeaf(0, 0))
                .ProjectAsync([v => v.LeafId], r => Convert.ToInt64(r.GetValue(0)))).Order().ToArray());
        }
        finally
        {
            await database.ExecuteAsync("DROP VIEW branch_leaf");
        }
    }

    // QA F-QA-5 (V3, V3d): a name attached inside the column lambda, after the Join, made the stored view join the
    // named rows ([] instead of [2]). The definition is checked when it is built, so it is refused before CREATE VIEW.
    [SkippableFact]
    public void A_cte_attached_after_the_view_join_is_refused_before_create_view()
    {
        database.RequireAvailable();
        var query = new MigrationBuilder(Db.Provider).From<Branch>();
        var leaves = QueryModel.SoftBranches(Db).AsCte("leaves");

        var error = Assert.Throws<InvalidOperationException>(() => query.AsView<BranchLeaf>(c =>
        {
            c.Join<Leaf, Branch>((b, l) => l.Id == b.Id);
            query.WhereIn(b => b.Rank, leaves, x => x.ParentId);
            c.Column(v => v.Id, b => b.Id).Column<Leaf>(v => v.LeafId, l => l.Id);
        }));

        Assert.Contains("the common table expression leaves has the name of the table leaves", error.Message);
    }

    // QA F-QA-4 (N9, N9b): PostgreSQL cuts a name to 63 bytes, so a longer one could hide a table or collide with a
    // second definition (42712). AsCte refuses it there; SQLite keeps whole names and reads it.
    [SkippableFact]
    public async Task A_name_longer_than_the_provider_keeps_is_refused()
    {
        database.RequireAvailable();
        var kept = new string('n', 63);
        // 63 characters, 64 UTF-8 bytes: a limit counted in characters would let it through (QA MR6).
        var longer = new string('n', 62) + "\u00e9";

        Assert.Equal(new long[] { 2L, 11 }, Ids(await QueryModel.Branches(Db)
            .WhereIn(b => b.Id, QueryModel.Branches(Db).Where(b => b.Rank == 2).AsCte(kept), x => x.Id)
            .OrderBy(b => b.Id).ToListAsync()));
        if (Db.Provider.Capabilities.MaxIdentifierBytes is { } limit)
        {
            var error = Assert.Throws<IdentifierTooLongException>(() => QueryModel.Branches(Db).AsCte(longer));
            Assert.Equal((64, limit), (error.Bytes, error.Limit));
        }
        else
        {
            Assert.Equal(new long[] { 2L, 11 }, Ids(await QueryModel.Branches(Db)
                .WhereIn(b => b.Id, QueryModel.Branches(Db).Where(b => b.Rank == 2).AsCte(longer), x => x.Id)
                .OrderBy(b => b.Id).ToListAsync()));
        }
    }

    // QA N2, N2b: a write whose WhereIn subquery reads a CTE ran; the documented rule refuses it, and nothing changes.
    [SkippableFact]
    public async Task A_write_whose_subquery_reads_a_cte_is_refused_and_changes_nothing()
    {
        database.RequireAvailable();
        var hot = QueryModel.Branches(Db).Where(b => b.Rank == 2).AsCte("rank_two");
        Query<Leaf> Nested() => QueryModel.Leaves(Db)
            .WhereIn(l => l.BranchId, (Query<Branch> s) => s.WhereIn(b => b.Id, hot, x => x.Id), b => b.Id);

        Assert.Contains("only reads",
            (await Assert.ThrowsAsync<InvalidOperationException>(() => Nested().DeleteAsync())).Message);
        Assert.Contains("only reads", (await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Nested().Set(l => l.Label, "gone").UpdateAsync())).Message);

        Assert.Equal(QueryModel.Leaves3.Length, await QueryModel.Leaves(Db).CountAsync());
        Assert.Empty(await QueryModel.Leaves(Db).Where(l => l.Label == "gone").ToListAsync());
        Assert.Equal(new long[] { 1L, 3 }, (await Nested().ToListAsync()).Select(l => l.Id).Order().ToArray());
    }

    // §803 provenance: ORML-115 FULL round 2 (reviewer-authored; placed unchanged).
    [SkippableFact]
    public async Task Cte_name_cannot_capture_a_correlated_filter_alias()
    {
        database.RequireAvailable();
        var cte = QueryModel.Branches(Db).AsCte("s0");

        var rows = await Db.Query(cte)
            .WhereExists<Leaf>((b, l) => l.Id == b.Id)
            .OrderBy(b => b.Id)
            .ToListAsync();

        Assert.Equal(new long[] { 1, 2, 3 }, rows.Select(b => b.Id).ToArray());
    }

    // A filter refused while it was translated reads no table, so the name it would have read stays free.
    [SkippableFact]
    public async Task A_refused_filter_leaves_the_name_of_the_table_it_named_free()
    {
        database.RequireAvailable();
        var query = QueryModel.Branches(Db);

        Assert.Throws<NotSupportedException>(() =>
            query.Where(b => global::Neemle.OrmLite.Db.Exists<Leaf>(l => l.BranchId == b.Id) && b.Name.Trim() == "root"));
        var rows = await Db.Query(query.AsCte("leaves")).OrderBy(b => b.Id).ToListAsync();

        Assert.Equal((await QueryModel.Branches(Db).OrderBy(b => b.Id).ToListAsync()).Select(b => b.Id),
            rows.Select(b => b.Id));
    }

    // A WhereIn or WhereExists refused as it is added reads no table, so the names it would have read stay free.
    [SkippableFact]
    public async Task A_refused_WhereIn_or_WhereExists_reads_no_table()
    {
        database.RequireAvailable();
        var branches = QueryModel.Branches(Db);
        var over = Db.Query(QueryModel.Branches(Db).AsCte("leaves"));

        Assert.Throws<NotSupportedException>(() => branches.WhereIn(b => b.Id + 1, (Query<Leaf> s) => s, l => l.BranchId));
        Assert.Throws<InvalidOperationException>(() => over.WhereExists<Leaf>((b, l) =>
            l.BranchId == b.Id && global::Neemle.OrmLite.Db.Exists<Loose>(x => x.Id == b.Id)));
        var all = (await QueryModel.Branches(Db).OrderBy(b => b.Id).ToListAsync()).Select(b => b.Id).ToArray();

        Assert.Equal(all, (await Db.Query(branches.AsCte("leaves")).OrderBy(b => b.Id).ToListAsync()).Select(b => b.Id));
        Assert.Equal(all, (await Db.Query(over.AsCte("loose")).OrderBy(b => b.Id).ToListAsync()).Select(b => b.Id));
    }

    [SkippableFact]
    public void Mismatched_names_providers_and_joins_are_refused_before_any_statement()
    {
        database.RequireAvailable();
        var other = new OrmContext(Db.DataSource,
            Db.Provider.Id == "sqlite" ? PostgresProvider.Instance : SqliteProvider.Instance);
        var foreign = QueryModel.Branches(other).AsCte("top");
        var first = QueryModel.Branches(Db).Where(b => b.Rank > 1).AsCte("same");
        var second = QueryModel.Branches(Db).Where(b => b.Rank > 2).AsCte("same");

        Assert.Contains("cannot be read by a",
            Assert.Throws<InvalidOperationException>(() => Db.Query(foreign)).Message);
        Assert.Contains("two different common table expressions are named same",
            Assert.Throws<InvalidOperationException>(() => Db.Query(first).WhereIn(b => b.Id, second)).Message);
        Assert.Equal(JoinError.UnsupportedSource,
            Assert.Throws<JoinReadException>(() => Db.Query(first).AsJoinSource("t")).Error);
        Assert.Equal(JoinError.UnsupportedSource,
            Assert.Throws<JoinReadException>(() => QueryModel.Branches(Db).WhereIn(b => b.Id, first).AsJoinSource("t")).Error);
        Assert.Equal(JoinError.UnknownSource,
            Assert.Throws<JoinReadException>(() => QueryModel.Branches(Db).AsJoinSource("t")).Error);
    }
}

public sealed class SqliteCteTests(SqliteDatabase database) : CteSuite<SqliteDatabase>(database), IClassFixture<SqliteDatabase>;

public sealed class PostgresCteTests(PostgresDatabase database)
    : CteSuite<PostgresDatabase>(database), IClassFixture<PostgresDatabase>;
