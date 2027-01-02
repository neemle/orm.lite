using Neemle.OrmLite.Nodes;
using static Neemle.OrmLite.Tests.Unit.Gaps.SqliteMigrationPlanner.Catalogue;

namespace Neemle.OrmLite.Tests.Unit.Gaps.SqliteMigrationPlanner;

public sealed class ReconcilePlanTests
{
    private const string Docs = "s2_docs";

    private const string Sql =
        "CREATE TABLE s2_docs (id integer PRIMARY KEY, price text COLLATE orm_decimal, name text, deleted_at text, "
        + "UNIQUE (name))";

    private static readonly object?[] DocsTable = Table(Docs, Sql);

    private static NodeList Cols(params string[] names) => NodeList.Of(names.Select(n => (Node)new ColumnRef(n)));

    private static CreateIndex OnName(string index = "ix") => new(index, Docs, Cols("name"));

    private static string Created(string index = "ix") =>
        $"CREATE INDEX IF NOT EXISTS \"{index}\" ON \"s2_docs\" (\"name\")";

    private static ReconcileIndex Guarded(string index = "ix") => new(OnName(index), Cols("NAME"));

    // The request the collision keys come with: a unique index over them on the live rows only.
    private static ReconcileIndex LiveOnly(params string[] keys) => new(
        new CreateIndex("ix_live", Docs, Cols(keys), true, new Where([new IsNull(new ColumnRef("deleted_at"))])),
        Cols([.. keys, "deleted_at"]),
        Cols(keys));

    private static ScriptedSqlite Present(params object?[][] schema) => new ScriptedSqlite()
        .Read(Schema, schema)
        .Read(Columns(Docs), Column("id", 1), Column("price"), Column("name"), Column("deleted_at"));

    [Fact(DisplayName = "a reconcile for a table that is not there plans nothing")]
    public async Task An_absent_table_plans_nothing()
    {
        var database = new ScriptedSqlite().Read(Schema);

        Assert.Empty(await Planning.PlanAsync(database, Guarded()));
    }

    [Fact(DisplayName = "a reconcile whose guard column is not there plans nothing")]
    public async Task An_absent_guard_column_plans_nothing()
    {
        var database = new ScriptedSqlite().Read(Schema, DocsTable).Read(Columns(Docs), Column("id", 1));

        Assert.Empty(await Planning.PlanAsync(database, Guarded()));
    }

    [Theory(DisplayName = "an index that is absent, or stored as declared, is only created")]
    [InlineData(null)]
    [InlineData("CREATE INDEX \"ix\" ON \"s2_docs\"   (\"name\")")]
    public async Task A_matching_index_is_not_dropped(string? stored)
    {
        object?[][] schema = stored is null
            ? [DocsTable, IndexObject("ix_other", Docs, "CREATE INDEX ix_other ON s2_docs (id)")]
            : [DocsTable, IndexObject("ix", Docs, stored)];
        var database = Present(DocsTable).Read(Schema, schema);

        Assert.Equal([Created()], await Planning.PlanAsync(database, Guarded()));
    }

    [Fact(DisplayName = "an index of the table stored with another definition is dropped and created")]
    public async Task A_changed_index_is_replaced()
    {
        var database = Present(DocsTable)
            .Read(Schema, DocsTable, IndexObject("ix", Docs, "CREATE INDEX \"ix\" ON \"s2_docs\" (\"id\")"));

        Assert.Equal(["DROP INDEX \"ix\"", Created()], await Planning.PlanAsync(database, Guarded()));
    }

    [Fact(DisplayName = "several reconciles are planned one after another")]
    public async Task Several_indexes_are_reconciled()
    {
        var database = Present(DocsTable).Read(Schema, DocsTable)
            .Read(Schema, DocsTable)
            .Read(Columns(Docs), Column("name"))
            .Read(Schema, DocsTable);

        var plan = await Planning.PlanAsync(database, new ReconcileIndexes([Guarded(), Guarded(index: "ix2")]));

        Assert.Equal([Created(), Created("ix2")], plan);
    }

    [Fact(DisplayName = "indexes that cannot be the total twin of a live-only index do not stop it")]
    public async Task Unrelated_indexes_do_not_collide()
    {
        var database = Present(DocsTable)
            .Read(
                Indexes(Docs),
                Listed("ix_plain"),
                Listed("ix_partial", true, partial: true),
                Listed("ix_one", true),
                Listed("ix_expression", true),
                Listed("ix_foreign", true))
            .Read(Members("ix_one"), Member("id"))
            .Read(Members("ix_expression"), Member("id"), Member(null))
            .Read(Members("ix_foreign"), Member("id"), Member("price"))
            .Read(Schema, DocsTable);

        Assert.Equal(
            [
                "CREATE UNIQUE INDEX IF NOT EXISTS \"ix_live\" ON \"s2_docs\" (\"id\", \"name\") "
                + "WHERE \"deleted_at\" IS NULL",
            ],
            await Planning.PlanAsync(database, LiveOnly("id", "name")));
    }

    [Theory(DisplayName = "a total unique index or constraint over the collision keys refuses the live-only index")]
    [InlineData("c", "index")]
    [InlineData("u", "constraint")]
    public async Task A_total_twin_collides(string origin, string owner)
    {
        var database = Present(DocsTable)
            .Read(Indexes(Docs), Listed("ux", true, origin))
            .Read(Members("ux"), Member("NAME"), Member("id"));

        var refusal = await Planning.RefusedAsync<InvalidOperationException>(database, LiveOnly("id", "name"));

        Assert.Equal(
            $"Live-only index ix_live on table s2_docs over columns (id, name) cannot take effect: {owner} ux is unique over "
            + "the same columns without a live-row predicate. Convert it with an explicit migration: create the partial "
            + "index, then drop the total one.",
            refusal.Message);
    }

    private static CreateIndex Over(Node term) => new("ix_term", Docs, [term]);

    private static readonly Dictionary<string, Node> Overriding = new()
    {
        ["lower"] = new Call(Fn.Lower, [new ColumnRef("price")]),
        ["lower in another case, descending"] = new OrderTerm(new Call(Fn.Lower, [new ColumnRef("PRICE")]), true),
        ["a collation"] = new OrderTerm(new ColumnRef("price"), false, Collation: "NOCASE"),
    };

    [Theory(DisplayName = "a collation or lower() on a decimal column is refused")]
    [InlineData("lower")]
    [InlineData("lower in another case, descending")]
    [InlineData("a collation")]
    public async Task A_term_that_overrides_a_decimal_is_refused(string name)
    {
        var database = new ScriptedSqlite().Read(Schema, DocsTable);

        var refusal = await Planning.RefusedAsync<NotSupportedException>(database, Over(Overriding[name]));

        Assert.StartsWith("Index 'ix_term' on 's2_docs': column '", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("is a decimal", refusal.Message, StringComparison.Ordinal);
    }

    private static readonly Dictionary<string, (Node Term, string Text)> Plain = new()
    {
        ["the column as it is"] = (new ColumnRef("price"), "\"price\""),
        ["an order without a collation"] = (new OrderTerm(new ColumnRef("price"), false), "\"price\" ASC"),
        ["two arguments"] = (
            new Call(Fn.Coalesce, [new ColumnRef("price"), new ColumnRef("name")]), "coalesce(\"price\", \"name\")"),
        ["a function of a function"] = (
            new Call(Fn.Length, [new Call(Fn.Lower, [new ColumnRef("price")])]), "length(lower(\"price\"))"),
        ["a term that is no column and no call"] = (new IntLit(1), "1"),
    };

    [Theory(DisplayName = "a term that overrides no column is written without reading the catalogue")]
    [InlineData("the column as it is")]
    [InlineData("an order without a collation")]
    [InlineData("two arguments")]
    [InlineData("a function of a function")]
    [InlineData("a term that is no column and no call")]
    public async Task A_plain_term_reads_nothing(string name)
    {
        var database = new ScriptedSqlite();

        var plan = await Planning.PlanAsync(database, Over(Plain[name].Term));

        Assert.Equal([$"CREATE INDEX IF NOT EXISTS \"ix_term\" ON \"s2_docs\" ({Plain[name].Text})"], plan);
    }

    [Theory(DisplayName = "lower() on a column that is no decimal, or on a table that is not there, is written")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_lowered_text_column_is_indexed(bool present)
    {
        var database = present ? new ScriptedSqlite().Read(Schema, DocsTable) : new ScriptedSqlite().Read(Schema);

        var plan = await Planning.PlanAsync(database, Over(new Call(Fn.Lower, [new ColumnRef("name")])));

        Assert.Equal(["CREATE INDEX IF NOT EXISTS \"ix_term\" ON \"s2_docs\" (lower(\"name\"))"], plan);
    }
}
