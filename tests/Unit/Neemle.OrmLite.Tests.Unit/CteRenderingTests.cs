using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Tests.Unit.Doubles;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit;

// ORML-115: a query named with AsCte and read by db.Query(cte) or WhereIn(column, cte) renders as ONE statement,
// WITH name AS (...) SELECT ..., with every parameter of the definition and of the reader in its own slot.
public sealed class CteRenderingTests
{
    private static (string Name, object? Value)[] Bound(Statement statement) =>
        statement.Parameters.Select(p => (p.Name, p.Value)).ToArray();

    [Fact]
    public void A_query_over_a_cte_renders_one_with_statement_and_numbers_the_reader_after_the_definition()
    {
        var db = Model.Pg();
        var cte = Model.Branches(db).Where(b => b.Rank > 1).AsCte("top");

        var statement = db.Query(cte).Where(b => b.Name == "x").CompileSelect();

        Assert.Equal(
            "WITH \"top\" AS (SELECT * FROM \"branches\" WHERE \"rank\" > @p0) SELECT * FROM \"top\" WHERE \"name\" = @p1",
            statement.Text);
        Assert.Equal([("p0", (object?)1), ("p1", "x")], Bound(statement));
    }

    [Fact]
    public void The_sqlite_spelling_is_the_same_statement()
    {
        var db = Model.Lite();
        var cte = Model.Branches(db).Where(b => b.Rank > 1).AsCte("top");

        Assert.Equal(
            "WITH \"top\" AS (SELECT * FROM \"branches\" WHERE \"rank\" > @p0) SELECT * FROM \"top\" WHERE \"name\" = @p1",
            db.Query(cte).Where(b => b.Name == "x").RenderSelect());
    }

    [Fact]
    public void WhereIn_over_a_cte_moves_the_definition_parameters_after_the_readers_own()
    {
        var db = Model.Pg();
        var cte = Model.Branches(db).Where(b => b.Rank > 1).AsCte("top");

        var statement = Model.Branches(db).Where(b => b.Rank < 5).WhereIn(b => b.Id, cte).Where(b => b.Name != "y")
            .CompileSelect();

        Assert.Equal(
            "WITH \"top\" AS (SELECT * FROM \"branches\" WHERE \"rank\" > @p1) SELECT * FROM \"branches\" "
            + "WHERE \"rank\" < @p0 AND \"id\" IN (SELECT \"id\" FROM \"top\") AND \"name\" <> @p2",
            statement.Text);
        Assert.Equal([("p0", (object?)5), ("p1", 1), ("p2", "y")], Bound(statement));
    }

    [Fact]
    public void WhereIn_reads_a_column_of_a_cte_of_another_type()
    {
        var db = Model.Pg();
        var cte = Model.Leaves(db).Where(l => l.Label == "hot").AsCte("hot_leaves");

        var statement = Model.Branches(db).WhereIn(b => b.Id, cte, l => l.BranchId).CompileSelect();

        Assert.Equal(
            "WITH \"hot_leaves\" AS (SELECT * FROM \"leaves\" WHERE \"label\" = @p0) SELECT * FROM \"branches\" "
            + "WHERE \"id\" IN (SELECT \"branch_id\" FROM \"hot_leaves\")",
            statement.Text);
        Assert.Equal([("p0", (object?)"hot")], Bound(statement));
    }

    [Fact]
    public void Two_ctes_with_parameters_on_both_sides_take_distinct_slots()
    {
        var db = Model.Pg();
        var ranked = Model.Branches(db).Where(b => b.Rank >= 2).AsCte("ranked");
        var named = Model.Branches(db).Where(b => b.Name == "a" || b.Name == "b").AsCte("named");

        var statement = db.Query(ranked).Where(b => b.Rank <= 9).WhereIn(b => b.Id, named).CompileSelect();

        Assert.Equal(
            "WITH \"ranked\" AS (SELECT * FROM \"branches\" WHERE \"rank\" >= @p0), "
            + "\"named\" AS (SELECT * FROM \"branches\" WHERE (\"name\" = @p2 OR \"name\" = @p3)) "
            + "SELECT * FROM \"ranked\" WHERE \"rank\" <= @p1 AND \"id\" IN (SELECT \"id\" FROM \"named\")",
            statement.Text);
        Assert.Equal([("p0", (object?)2), ("p1", 9), ("p2", "a"), ("p3", "b")], Bound(statement));
    }

    [Fact]
    public void A_cte_made_from_a_query_over_another_cte_carries_its_own_definition()
    {
        var db = Model.Pg();
        var inner = Model.Branches(db).Where(b => b.Rank > 1).AsCte("inner_set");
        var outer = db.Query(inner).Where(b => b.Rank < 8).AsCte("outer_set");

        var statement = db.Query(outer).Where(b => b.Name == "z").CompileSelect();

        Assert.Equal(
            "WITH \"outer_set\" AS (WITH \"inner_set\" AS (SELECT * FROM \"branches\" WHERE \"rank\" > @p0) "
            + "SELECT * FROM \"inner_set\" WHERE \"rank\" < @p1) SELECT * FROM \"outer_set\" WHERE \"name\" = @p2",
            statement.Text);
        Assert.Equal([("p0", (object?)1), ("p1", 8), ("p2", "z")], Bound(statement));
    }

    [Fact]
    public void The_same_cte_read_twice_is_defined_once()
    {
        var db = Model.Pg();
        var cte = Model.Branches(db).Where(b => b.Rank > 1).AsCte("top");

        var statement = db.Query(cte).WhereIn(b => b.ParentId, cte, b => b.Id).CompileSelect();

        Assert.Equal(
            "WITH \"top\" AS (SELECT * FROM \"branches\" WHERE \"rank\" > @p0) SELECT * FROM \"top\" "
            + "WHERE \"parent_id\" IN (SELECT \"id\" FROM \"top\")",
            statement.Text);
        Assert.Equal([("p0", (object?)1)], Bound(statement));
    }

    [Fact]
    public void A_cte_freezes_the_query_as_it_stood()
    {
        var db = Model.Pg();
        var source = Model.Branches(db).Where(b => b.Rank > 1);
        var cte = source.AsCte("top");
        source.Where(b => b.Name == "later");

        Assert.Equal(
            "WITH \"top\" AS (SELECT * FROM \"branches\" WHERE \"rank\" > @p0) SELECT * FROM \"top\"",
            db.Query(cte).RenderSelect());
        Assert.Equal(2, source.BoundParameters.Count);
        Assert.Equal("SELECT * FROM \"branches\" WHERE \"rank\" > @p0 AND \"name\" = @p1", source.RenderSelect());
    }

    [Fact]
    public void A_cte_inside_a_WhereIn_subquery_takes_the_slots_after_the_outer_query()
    {
        var db = Model.Pg();
        var cte = Model.Branches(db).Where(b => b.Rank > 1).AsCte("top");

        var statement = Model.Leaves(db).Where(l => l.Label == "a")
            .WhereIn(l => l.BranchId, (Query<Branch> sub) => sub.Where(b => b.Name == "n").WhereIn(b => b.Id, cte),
                b => b.Id)
            .CompileSelect();

        Assert.Equal(
            "SELECT * FROM \"leaves\" WHERE \"label\" = @p0 AND \"branch_id\" IN (WITH \"top\" AS "
            + "(SELECT * FROM \"branches\" WHERE \"rank\" > @p2) SELECT \"id\" FROM \"branches\" "
            + "WHERE \"name\" = @p1 AND \"id\" IN (SELECT \"id\" FROM \"top\"))",
            statement.Text);
        Assert.Equal([("p0", (object?)"a"), ("p1", "n"), ("p2", 1)], Bound(statement));
    }

    [Fact]
    public void A_cte_named_in_a_WhereIn_subquery_keeps_its_own_base()
    {
        var db = Model.Pg();
        Cte<Branch>? captured = null;
        Model.Leaves(db).Where(l => l.Label == "a")
            .WhereIn(l => l.BranchId, (Query<Branch> sub) =>
            {
                captured = sub.Where(b => b.Rank > 3).AsCte("from_sub");
                return sub;
            }, b => b.Id);

        var statement = db.Query(captured!).CompileSelect();

        Assert.Equal(
            "WITH \"from_sub\" AS (SELECT * FROM \"branches\" WHERE \"rank\" > @p0) SELECT * FROM \"from_sub\"",
            statement.Text);
        Assert.Equal([("p0", (object?)3)], Bound(statement));
    }

    [Fact]
    public void The_definition_keeps_its_own_live_filter_and_the_reader_adds_none()
    {
        var db = Model.Pg();

        Assert.Equal(
            "WITH \"live\" AS (SELECT * FROM \"drafts\" WHERE \"deleted_at\" IS NULL) SELECT * FROM \"live\"",
            db.Query(Model.Drafts(db).AsCte("live")).RenderSelect());
        Assert.Equal(
            "WITH \"every\" AS (SELECT * FROM \"drafts\") SELECT * FROM \"every\"",
            db.Query(Model.Drafts(db).IncludingDeleted().AsCte("every")).RenderSelect());
    }

    [Fact]
    public void Every_read_terminal_carries_the_definition()
    {
        var db = Model.Pg();
        var cte = Model.Branches(db).Where(b => b.Rank > 1).AsCte("top");
        const string With = "WITH \"top\" AS (SELECT * FROM \"branches\" WHERE \"rank\" > @p0) ";

        Assert.Equal(With + "SELECT \"name\" FROM \"top\"", db.Query(cte).RenderProject([b => b.Name]));
        Assert.Equal(With + "SELECT \"name\" FROM \"top\"", db.Query(cte).ProjectColumn(b => b.Name).RenderProjection());
        Assert.Equal(With + "SELECT \"name\" FROM \"top\" LIMIT 1", db.Query(cte).RenderScalar(b => b.Name));
        Assert.Equal(With + "SELECT count(*) FROM \"top\"", db.Query(cte).AggregateCount().RenderAggregates());
        var grouping = db.Query(cte).GroupBy(b => b.Rank);
        grouping.Count();
        Assert.Equal(With + "SELECT \"rank\", count(*) FROM \"top\" GROUP BY \"rank\"", grouping.RenderSelect());
    }

    [Fact]
    public void An_array_parameter_expanded_by_sqlite_inside_a_cte_keeps_its_own_slot()
    {
        var db = Model.Lite();
        long[] ids = [4, 5];
        var cte = Model.Branches(db).Where(b => Db.AnyOf(b.Id, ids)).AsCte("picked");

        long?[] parents = [7];
        var statement = Model.Branches(db).Where(b => Db.AnyOf(b.ParentId, parents)).WhereIn(b => b.Id, cte)
            .CompileSelect();

        Assert.Equal(
            "WITH \"picked\" AS (SELECT * FROM \"branches\" WHERE \"id\" IN (@p1_0, @p1_1)) SELECT * FROM \"branches\" "
            + "WHERE \"parent_id\" IN (@p0_0) AND \"id\" IN (SELECT \"id\" FROM \"picked\")",
            statement.Text);
        Assert.Equal([("p0_0", (object?)7L), ("p1_0", 4L), ("p1_1", 5L)], Bound(statement));
    }

    [Fact]
    public void A_name_is_required()
    {
        var query = Model.Branches(Model.Pg());

        Assert.Throws<ArgumentNullException>(() => query.AsCte(null!));
        Assert.Throws<ArgumentException>(() => query.AsCte(" "));
        Assert.Throws<ArgumentNullException>(() => Model.Pg().Query<Branch>(null!));
        Assert.Throws<ArgumentNullException>(() => ((OrmContext)null!).Query(query.AsCte("x")));
        Assert.Throws<ArgumentNullException>(() => query.WhereIn(b => b.Id, (Cte<Branch>)null!));
    }

    [Fact]
    public void A_name_that_hides_the_source_table_and_a_masked_query_are_refused()
    {
        var db = Model.Pg();

        var hidden = Assert.Throws<ArgumentException>(() => Model.Branches(db).AsCte("Branches"));
        var masked = Assert.Throws<InvalidOperationException>(() => Model.Branches(db).Redact(b => b.Name).AsCte("m"));

        Assert.Contains("would hide the table it reads", hidden.Message);
        Assert.Contains("cannot be named", masked.Message);
    }

    [Fact]
    public void A_row_lock_on_a_read_of_a_cte_is_refused()
    {
        var db = Model.Pg();
        var cte = Model.Branches(db).AsCte("top");

        var errors = new[]
        {
            Assert.Throws<InvalidOperationException>(() => db.Query(cte).ForUpdate()),
            Assert.Throws<InvalidOperationException>(() => db.Query(cte).ForUpdate(LockWait.SkipLocked)),
            Assert.Throws<InvalidOperationException>(() => db.Query(cte).ForNoKeyUpdate()),
            Assert.Throws<InvalidOperationException>(() => db.Query(cte).ForNoKeyUpdate(LockWait.NoWait)),
        };
        Assert.All(errors, e => Assert.Contains("takes no row lock", e.Message));
        Assert.EndsWith("FOR UPDATE", Model.Branches(db).WhereIn(b => b.Id, cte).ForUpdate().RenderSelect(),
            StringComparison.Ordinal);
    }

    [Fact]
    public void Two_different_ctes_of_one_name_are_refused()
    {
        var db = Model.Pg();
        var first = Model.Branches(db).Where(b => b.Rank > 1).AsCte("same");
        var second = Model.Branches(db).Where(b => b.Rank > 2).AsCte("same");

        var error = Assert.Throws<InvalidOperationException>(() => db.Query(first).WhereIn(b => b.Id, second));

        Assert.Contains("two different common table expressions are named same", error.Message);
    }

    [Fact]
    public void A_cte_named_like_the_table_of_the_query_that_filters_by_it_is_refused()
    {
        var db = Model.Pg();
        var hot = Model.Leaves(db).Where(l => l.Label == "hot").AsCte("Branches");

        var error = Assert.Throws<InvalidOperationException>(() =>
            Model.Branches(db).WhereIn(b => b.Id, hot, l => l.BranchId));

        Assert.Contains("the common table expression Branches has the name of the table branches", error.Message);
        // Read directly, the named read is the table of the query, so the same name hides nothing.
        Assert.Equal(
            "WITH \"branches\" AS (SELECT * FROM \"leaves\" WHERE \"label\" = @p0) SELECT * FROM \"branches\" WHERE \"branch_id\" > @p1",
            db.Query(Model.Leaves(db).Where(l => l.Label == "hot").AsCte("branches")).Where(l => l.BranchId > 1)
                .RenderSelect());
    }

    // QA F-QA-2: a name equal to a table read anywhere else in the statement would make that read return the named
    // rows. Each case is refused while the query is composed; the cases carry QA's probe numbers.
    [Fact]
    public void A_cte_named_like_a_table_read_anywhere_in_the_statement_is_refused()
    {
        var db = Model.Pg();
        var leavesCte = Model.Branches(db).Where(b => b.Rank == 2).AsCte("leaves");
        var looseCte = Model.Branches(db).Where(b => b.Rank == 2).AsCte("loose");
        var allLoose = Model.Looses(db).AsCte("all_loose");
        string Hides(Func<object> compose) => Assert.Throws<InvalidOperationException>(compose).Message;

        Assert.Contains("the common table expression leaves has the name of the table leaves that the statement also "
            + "reads", Hides(() => Model.Branches(db).WhereIn(b => b.Rank, leavesCte, x => x.Rank)
                .WhereIn(b => b.Id, (Query<Leaf> sub) => sub, l => l.Id)));                                        // P1
        Assert.Contains("has the name of the table leaves", Hides(() => Model.Branches(db)
            .WhereIn(b => b.Id, (Query<Leaf> sub) => sub, l => l.Id).WhereIn(b => b.Rank, leavesCte, x => x.Rank))); // P1b
        Assert.Contains("has the name of the table loose", Hides(() => Model.Branches(db)
            .WhereIn(b => b.Id, looseCte, x => x.Id).WhereIn(b => b.Id, allLoose, x => x.Id)));                   // P2
        Assert.Contains("has the name of the table loose", Hides(() => Model.Branches(db)
            .WhereIn(b => b.Id, allLoose, x => x.Id).WhereIn(b => b.Id, looseCte, x => x.Id)));                    // P2b
        Assert.Contains("has the name of the table loose", Hides(() => db.Query(looseCte)
            .WhereIn(b => b.Id, (Query<Loose> sub) => sub, x => x.Id)));                                           // P3
        Assert.Contains("has the name of the table loose", Hides(() => Model.Branches(db)
            .WhereIn(b => b.Id, (Query<Loose> sub) => sub, x => x.Id)
            .WhereIn(b => b.Id, Model.Branches(db).AsCte("LOOSE"), x => x.Id)));                                   // P8
        Assert.Contains("has the name of the table leaves", Hides(() => Model.Branches(db)
            .WhereIn(b => b.Id, leavesCte, x => x.Id).WhereExists<Leaf>((b, l) => l.BranchId == b.Id)));
        Assert.Contains("has the name of the table leaves", Hides(() => Model.Branches(db)
            .WhereExists<Leaf>((b, l) => l.BranchId == b.Id).WhereIn(b => b.Id, leavesCte, x => x.Id)));
        Assert.Contains("two different common table expressions are named top and Top", Hides(() => Model.Branches(db)
            .WhereIn(b => b.Id, Model.Branches(db).AsCte("top"), x => x.Id)
            .WhereIn(b => b.Id, Model.Branches(db).Where(b => b.Rank > 1).AsCte("Top"), x => x.Id)));             // P6
    }

    [Fact]
    public void A_name_the_query_reads_or_the_tree_reads_use_cannot_be_given()
    {
        var db = Model.Pg();
        var top = Model.Branches(db).AsCte("top");

        Assert.Contains("orm_hierarchy is the name the tree reads", Assert.Throws<ArgumentException>(() =>
            Model.Branches(db).AsCte("ORM_Hierarchy")).Message.ToLowerInvariant());                              // P5
        Assert.Contains("would hide the table it reads", Assert.Throws<ArgumentException>(() =>
            Model.Branches(db).WhereIn(b => b.Id, (Query<Leaf> sub) => sub, l => l.BranchId).AsCte("Leaves")).Message); // P7
        Assert.Contains("would hide the table it reads",
            Assert.Throws<ArgumentException>(() => db.Query(top).AsCte("TOP")).Message);
    }

    [Fact]
    public void A_refused_name_leaves_the_query_as_it_was()
    {
        var db = Model.Pg();
        var query = Model.Branches(db).WhereIn(b => b.Id, (Query<Leaf> sub) => sub, l => l.BranchId);
        var before = query.RenderSelect();
        var hiding = Model.Branches(db).WhereIn(b => b.Id, Model.Looses(db).AsCte("reads_loose"), x => x.Id)
            .AsCte("leaves");

        Assert.Throws<InvalidOperationException>(() => query.WhereIn(b => b.Id, hiding, x => x.Id));

        Assert.Equal(before, query.RenderSelect());
        // The refused definition left no read of loose behind, so the name loose is still admitted.
        Assert.StartsWith("WITH \"loose\" AS", query.WhereIn(b => b.Id, Model.Branches(db).AsCte("loose"), x => x.Id)
            .RenderSelect(), StringComparison.Ordinal);
    }

    // QA F-QA-3: the Join of a view defined from a query reads its table inside the stored view, where a name of the
    // query's WITH would hide it. Refused before the definition exists; checking records nothing on the query.
    [Fact]
    public void A_view_join_of_a_table_a_cte_name_hides_is_refused()
    {
        var db = Model.Pg();
        var hiding = Model.Branches(db).WhereIn(b => b.Rank, Model.Branches(db).AsCte("leaves"), x => x.Rank);
        var query = Model.Branches(db).WhereIn(b => b.Id, Model.Branches(db).Where(b => b.Rank == 2).AsCte("rank_two"),
            x => x.Id);

        var error = Assert.Throws<InvalidOperationException>(() => hiding.AsView<BranchLeaf>(c => c
            .Join<Leaf, Branch>((b, l) => l.BranchId == b.Id).Column(v => v.Id, b => b.Id)
            .Column<Leaf>(v => v.LeafId, l => l.Id)));
        var view = query.AsView<BranchLeaf>(c => c.Join<Leaf, Branch>((b, l) => l.BranchId == b.Id)
            .Column(v => v.Id, b => b.Id).Column<Leaf>(v => v.LeafId, l => l.Id));

        Assert.Contains("the common table expression leaves has the name of the table leaves", error.Message);
        var text = PostgresProvider.Instance.CreateSerializer().Serialize(view.Query).Text;
        Assert.StartsWith("WITH \"rank_two\" AS", text, StringComparison.Ordinal);
        Assert.Contains("JOIN \"leaves\"", text, StringComparison.Ordinal);
        // The view's Join left no read of leaves on the query, so the name leaves is still free for it.
        Assert.Contains("WITH \"rank_two\" AS", query.WhereIn(b => b.Id, Model.Branches(db).AsCte("leaves"), x => x.Id)
            .RenderSelect(), StringComparison.Ordinal);
    }

    // §803 FULL round 2: a correlated filter's generated alias s0 captured the outer qualifier of a query over a CTE
    // named s0; an alias spelled like the table the query reads is skipped.
    [Fact]
    public void A_correlated_alias_skips_the_name_of_the_cte_the_query_reads()
    {
        var db = Model.Pg();

        var text = db.Query(Model.Branches(db).AsCte("S0")).WhereExists<Leaf>((b, l) => l.Id == b.Id).RenderSelect();

        Assert.Contains("EXISTS (SELECT 1 FROM \"leaves\" s1 WHERE s1.\"id\" = \"S0\".\"id\")", text,
            StringComparison.Ordinal);
    }

    // QA F-QA-5: a name attached to the query after the Join, inside the column lambda, hides the joined table just
    // the same; the definition is checked as a whole when it is built, so the order does not matter.
    [Fact]
    public void A_cte_attached_after_the_view_join_is_refused()
    {
        var db = Model.Pg();
        var query = Model.Branches(db);
        var leaves = Model.Branches(db).AsCte("leaves");

        var error = Assert.Throws<InvalidOperationException>(() => query.AsView<BranchLeaf>(c =>
        {
            c.Join<Leaf, Branch>((b, l) => l.BranchId == b.Id);
            query.WhereIn(b => b.Rank, leaves, x => x.Rank);
            c.Column(v => v.Id, b => b.Id).Column<Leaf>(v => v.LeafId, l => l.Id);
        }));

        Assert.Contains("the common table expression leaves has the name of the table leaves", error.Message);
    }

    // QA F-QA-4: PostgreSQL keeps 63 bytes of a name, so a longer one could be cut into a table's name or a second
    // definition's; AsCte refuses it where the provider declares a limit, as the DDL and the joins do.
    [Fact]
    public void A_name_longer_than_the_provider_keeps_is_refused()
    {
        var kept = new string('n', 63);
        var cut = new string('n', 62) + "\u00e9";

        var error = Assert.Throws<IdentifierTooLongException>(() => Model.Branches(Model.Pg()).AsCte(cut));

        Assert.Equal((64, 63), (error.Bytes, error.Limit));
        Assert.Contains("common table expression", error.Message);
        Assert.Equal(kept, Model.Branches(Model.Pg()).AsCte(kept).Name);
        Assert.Equal(cut, Model.Branches(Model.Lite()).AsCte(cut).Name);
    }

    // The documented rule: a query that reads a named read only reads, also when only a WhereIn subquery reads it.
    [Fact]
    public void A_write_whose_subquery_reads_a_cte_is_refused()
    {
        var source = new ScriptedDataSource();
        var db = Model.Pg(source);
        var none = Model.Branches(db).Where(b => b.Rank == 99).AsCte("none");
        Query<Leaf> Nested() => Model.Leaves(db)
            .WhereIn(l => l.BranchId, (Query<Branch> s) => s.WhereIn(b => b.Id, none, x => x.Id), b => b.Id);

        Assert.Contains("only reads", Assert.Throws<InvalidOperationException>(() => Nested().RenderDelete()).Message);
        Assert.Contains("only reads", Assert.Throws<InvalidOperationException>(() =>
            Nested().Set(l => l.Label, "z").RenderUpdate()).Message);
        Assert.StartsWith("SELECT * FROM \"leaves\" WHERE \"branch_id\" IN (WITH \"none\" AS",
            Nested().RenderSelect(), StringComparison.Ordinal);
        Assert.Empty(source.Executed);
    }

    [Fact]
    public void A_cte_of_one_provider_is_refused_by_a_query_of_another()
    {
        var cte = Model.Branches(Model.Pg()).AsCte("top");

        var error = Assert.Throws<InvalidOperationException>(() => Model.Lite().Query(cte));

        Assert.Contains("was made for postgres and cannot be read by a sqlite query", error.Message);
    }

    [Fact]
    public void A_write_over_a_cte_is_refused_before_any_statement()
    {
        var source = new ScriptedDataSource();
        var db = Model.Pg(source);
        var cte = Model.Branches(db).Where(b => b.Rank > 1).AsCte("top");

        Assert.Contains("only reads",
            Assert.Throws<InvalidOperationException>(() => db.Query(cte).Where(b => b.Id == 1).RenderDelete()).Message);
        var error = Assert.Throws<InvalidOperationException>(() =>
            Model.Branches(db).WhereIn(b => b.Id, cte).Set(b => b.Name, "n").RenderUpdate());
        Assert.Contains("only reads", error.Message);
        Assert.Contains("only reads", Assert.Throws<InvalidOperationException>(() =>
            db.Query(cte).RenderInsertMany([new Row<Branch>().With(b => b.Id, 1L)])).Message);
        Assert.Equal("DELETE FROM \"branches\" WHERE \"id\" = @p0",
            Model.Branches(db).Where(b => b.Id == 1).RenderDelete());
        Assert.Equal("INSERT INTO \"branches\" (\"id\") VALUES (@p0)",
            Model.Branches(db).RenderInsertMany([new Row<Branch>().With(b => b.Id, 1L)]).Sql);
        Assert.Empty(source.Executed);
    }

    [Fact]
    public void A_join_over_a_cte_is_refused()
    {
        var db = Model.Pg();
        var cte = Model.Branches(db).AsCte("top");

        Assert.Equal(JoinError.UnsupportedSource,
            Assert.Throws<JoinReadException>(() => db.Query(cte).AsJoinSource("t")).Error);
        Assert.Equal(JoinError.UnsupportedSource,
            Assert.Throws<JoinReadException>(() => Model.Branches(db).WhereIn(b => b.Id, cte).AsJoinSource("t")).Error);
        Assert.Equal(JoinError.UnknownSource,
            Assert.Throws<JoinReadException>(() => Model.Branches(db).AsJoinSource("t")).Error);
    }

    [Fact]
    public async Task Each_read_runs_one_statement_that_starts_with_the_definition()
    {
        var source = new ScriptedDataSource()
            .Returns(Model.Walk((1, null, "a", 0)))
            .ReturnsScalar(3L)
            .ReturnsScalar(2L)
            .ReturnsScalar(6L);
        var db = Model.Pg(source);
        var cte = Model.Branches(db).Where(b => b.Rank > 1).AsCte("top");

        var rows = await db.Query(cte).ToListAsync();
        var count = await db.Query(cte).CountAsync();
        var any = await db.Query(cte).AnyAsync();
        var sum = await db.Query(cte).SumAsync(b => b.Id);

        Assert.Equal([new Branch(1, null, "a", 0)], rows);
        Assert.Equal(3, count);
        Assert.True(any);
        Assert.Equal(6, sum);
        Assert.Equal(4, source.Executed.Count);
        Assert.All(source.Executed, e => Assert.StartsWith("WITH \"top\" AS (", e.Text, StringComparison.Ordinal));
        Assert.Equal("WITH \"top\" AS (SELECT * FROM \"branches\" WHERE \"rank\" > @p0) "
            + "SELECT coalesce(sum(\"id\"), 0) FROM \"top\"", source.Executed[3].Text);
        Assert.All(source.Executed, e => Assert.Equal([("p0", (object?)1)], e.Parameters));
    }

    // A WhereIn or WhereExists refused as it is added reads no table, so the names it would have read stay free.
    [Fact]
    public void A_refused_WhereIn_or_WhereExists_reads_no_table()
    {
        foreach (var db in new[] { Model.Pg(), Model.Lite() })
        {
            var branches = Model.Branches(db);
            var over = db.Query(Model.Branches(db).AsCte("leaves"));

            Assert.Throws<NotSupportedException>(() =>
                branches.WhereIn(b => b.Id + 1, (Query<Leaf> s) => s, l => l.BranchId));
            Assert.Contains("would hide that table", Assert.Throws<InvalidOperationException>(() =>
                over.WhereExists<Leaf>((b, l) => l.BranchId == b.Id && Db.Exists<Loose>(x => x.Id == b.Id))).Message);

            Assert.Equal("WITH \"leaves\" AS (SELECT * FROM \"branches\") SELECT * FROM \"leaves\"",
                db.Query(branches.AsCte("leaves")).RenderSelect());
            Assert.Equal("WITH \"loose\" AS (WITH \"leaves\" AS (SELECT * FROM \"branches\") SELECT * FROM \"leaves\") "
                + "SELECT * FROM \"loose\"", db.Query(over.AsCte("loose")).RenderSelect());
        }
    }
}
