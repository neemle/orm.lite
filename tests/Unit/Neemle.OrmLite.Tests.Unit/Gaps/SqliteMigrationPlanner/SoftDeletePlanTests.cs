using Neemle.OrmLite.Nodes;
using static Neemle.OrmLite.Tests.Unit.Gaps.SqliteMigrationPlanner.Catalogue;

namespace Neemle.OrmLite.Tests.Unit.Gaps.SqliteMigrationPlanner;

public sealed class SoftDeletePlanTests
{
    private const string Docs = "s2_docs";

    private const string Key = "column:s2_docs.deleted_at";

    private const string LiveKey = "index:ix_live";

    private const string Add = "ALTER TABLE \"s2_docs\" ADD COLUMN \"deleted_at\" text";

    private const string Drop = "ALTER TABLE \"s2_docs\" DROP COLUMN \"deleted_at\"";

    private const string CountSoft = "SELECT count(*) FROM \"s2_docs\" WHERE \"deleted_at\" IS NOT NULL";

    private static readonly object?[] DocsTable = Table(Docs, "CREATE TABLE s2_docs (id, a, b, deleted_at)");

    private static SoftDeleteColumn Up => new(Docs, "0100", false);

    private static SoftDeleteColumn Down => new(Docs, "0100", true);

    private static ScriptedSqlite WithSoftColumn() =>
        new ScriptedSqlite().Read(Columns(Docs), Column("id", 1), Column("DELETED_AT"));

    [Fact(DisplayName = "soft delete adds the column and records the version that added it")]
    public async Task The_column_is_added_and_marked()
    {
        var database = new ScriptedSqlite().Read(Columns(Docs), Column("id", 1));

        Assert.Equal([Add, .. Remember(Key, "0100")], await Planning.PlanAsync(database, Up));
    }

    [Fact(DisplayName = "soft delete of a table that has the column plans nothing")]
    public async Task A_present_column_is_left() => Assert.Empty(await Planning.PlanAsync(WithSoftColumn(), Up));

    [Fact(DisplayName = "the column stays when no marker says that a migration added it")]
    public async Task An_unmarked_column_is_not_removed()
    {
        var database = WithSoftColumn().Read(Schema, DocsTable);

        Assert.Empty(await Planning.PlanAsync(database, Down));
    }

    [Fact(DisplayName = "the column stays when its marker names another version")]
    public async Task A_column_of_another_version_is_not_removed()
    {
        var database = WithSoftColumn().Read(Schema, MarkerTable()).Read(Marker(Key), ["0099"]);

        Assert.Empty(await Planning.PlanAsync(database, Down));
    }

    [Fact(DisplayName = "the column is not removed while a row is soft-deleted")]
    public async Task Soft_rows_refuse_the_removal()
    {
        var database = WithSoftColumn()
            .Read(Schema, MarkerTable())
            .Read(Marker(Key), ["0100"])
            .Read(CountSoft, [3L]);

        var refusal = await Planning.RefusedAsync<InvalidOperationException>(database, Down);

        Assert.Equal("cannot drop deleted_at from s2_docs: 3 soft-deleted row(s) would read as live", refusal.Message);
    }

    // The drop of the column forgets the marker, and the removal forgets it again. Only the effect is asserted: the
    // column is dropped once, the forget may appear once or twice, and the reads of the second one may be made or
    // left out.
    [Fact(DisplayName = "the column of this version with no soft row is dropped, and its marker forgotten after it")]
    public async Task The_column_is_removed()
    {
        object?[][] schema = [DocsTable, MarkerTable()];
        var database = WithSoftColumn()
            .Read(Schema, schema)
            .Read(Marker(Key), ["0100"])
            .Read(CountSoft, [0L])
            .Read(Columns(Docs), Column("id", 1), Column("deleted_at"))
            .Read(Indexes(Docs))
            .Read(Schema, schema)
            .Read(KeysOf(Docs))
            .Read(KeysOf("orm_object_markers"))
            .Read(Schema, schema)
            .Read(Schema, schema)
            .Read(Indexes(Docs))
            .Read(Schema, schema)
            .Read(Marker(Key), ["0100"])
            .MayRead(Schema, schema)
            .MayRead(Marker(Key), ["0100"]);

        var plan = await Planning.PlanAsync(database, Down);

        Assert.Equal([Drop, Forget(Key)], plan.Distinct());
        Assert.Equal(Drop, plan[0]);
        Assert.Single(plan, statement => statement == Drop);
        Assert.InRange(plan.Count, 2, 3);
    }

    private static readonly NodeList Terms = [new ColumnRef("a"), new ColumnRef("b")];

    private static ConvertToLiveOnlyIndex Convert(bool revert, NodeList? terms = null, bool declared = false) =>
        new(Docs, terms ?? Terms, "deleted_at", "uq_total", "ix_live", declared, "0100", revert);

    private const string Live =
        "CREATE UNIQUE INDEX IF NOT EXISTS \"ix_live\" ON \"s2_docs\" (\"a\", \"b\") WHERE \"deleted_at\" IS NULL";

    private const string Total = "CREATE UNIQUE INDEX IF NOT EXISTS \"uq_total\" ON \"s2_docs\" (\"a\", \"b\")";

    [Fact(DisplayName = "a live-only index is just created when the table has no total index")]
    public async Task No_total_index_creates_the_live_one()
    {
        var database = new ScriptedSqlite().Read(Indexes(Docs), Listed("ix_other", true));

        Assert.Equal([Live], await Planning.PlanAsync(database, Convert(revert: false)));
    }

    [Fact(DisplayName = "a total index owned by a constraint does not convert")]
    public async Task A_constraint_index_is_refused()
    {
        var database = new ScriptedSqlite().Read(Indexes(Docs), Listed("UQ_TOTAL", true, "u"));

        var refusal = await Planning.RefusedAsync<NotSupportedException>(database, Convert(revert: false));

        Assert.Equal(
            "index 'uq_total' is owned by a constraint of table 's2_docs'; SQLite cannot drop a constraint's index, so "
            + "only a plain unique index converts.",
            refusal.Message);
    }

    [Fact(DisplayName = "a plain total index is replaced: the live one is created and marked, then the total one dropped")]
    public async Task A_total_index_is_replaced()
    {
        var database = new ScriptedSqlite()
            .Read(Indexes(Docs), Listed("sqlite_autoindex_s2_docs_1", true, "pk"), Listed("uq_total", true));

        var plan = await Planning.PlanAsync(database, Convert(revert: false));

        Assert.Equal([Live, .. Remember(LiveKey, "0100"), "DROP INDEX \"uq_total\""], plan);
    }

    [Fact(DisplayName = "a revert of a conversion that this version did not make plans nothing")]
    public async Task A_revert_of_another_version_plans_nothing()
    {
        var database = new ScriptedSqlite().Read(Schema, MarkerTable()).Read(Marker(LiveKey), ["0099"]);

        Assert.Empty(await Planning.PlanAsync(database, Convert(revert: true)));
    }

    private const string Duplicates =
        "SELECT 1 FROM \"s2_docs\" WHERE \"a\" IS NOT NULL AND \"b\" IS NOT NULL GROUP BY \"a\", \"b\" "
        + "HAVING count(*) > 1 LIMIT 1";

    private static ScriptedSqlite Marked(string duplicates, params object?[][] rows) => new ScriptedSqlite()
        .Read(Schema, MarkerTable())
        .Read(Marker(LiveKey), ["0100"])
        .Read(duplicates, rows);

    [Theory(DisplayName = "a revert restores the total index, drops the live one unless it is declared, and forgets the marker")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_revert_restores_the_total_index(bool declared)
    {
        var plan = await Planning.PlanAsync(Marked(Duplicates), Convert(revert: true, declared: declared));

        string[] live = declared ? [] : ["DROP INDEX \"ix_live\""];
        Assert.Equal([Total, .. live, Forget(LiveKey)], plan);
    }

    [Fact(DisplayName = "a revert is refused while two rows hold one key, and names the key terms")]
    public async Task A_duplicate_key_refuses_the_revert()
    {
        var database = Marked(Duplicates, [1L]);

        var refusal = await Planning.RefusedAsync<InvalidOperationException>(database, Convert(revert: true));

        Assert.Equal(
            "cannot recreate unique index uq_total on s2_docs (a, b): a duplicate key exists, nothing was deleted",
            refusal.Message);
    }

    [Fact(DisplayName = "a lowered key term groups by its lowered form and requires its column once")]
    public async Task A_lowered_term_is_grouped_lowered()
    {
        NodeList terms = [new ColumnRef("a"), new Call(Fn.Lower, [new ColumnRef("a")])];
        var database = Marked(
            "SELECT 1 FROM \"s2_docs\" WHERE \"a\" IS NOT NULL GROUP BY \"a\", lower(\"a\") HAVING count(*) > 1 LIMIT 1");

        var plan = await Planning.PlanAsync(database, Convert(revert: true, terms));

        Assert.Equal("CREATE UNIQUE INDEX IF NOT EXISTS \"uq_total\" ON \"s2_docs\" (\"a\", lower(\"a\"))", plan[0]);
    }

    [Fact(DisplayName = "a key term that is neither a column nor a lowered column is refused")]
    public async Task An_unreadable_key_term_is_refused()
    {
        NodeList terms = [new Call(Fn.Length, [new ColumnRef("a")])];
        var database = new ScriptedSqlite().Read(Schema, MarkerTable()).Read(Marker(LiveKey), ["0100"]);

        var refusal = await Planning.RefusedAsync<ArgumentException>(database, Convert(revert: true, terms));

        Assert.StartsWith("a key term is a column or a lowered column, not ", refusal.Message, StringComparison.Ordinal);
    }
}
