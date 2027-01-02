using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Sqlite;
using static Neemle.OrmLite.Tests.Unit.Gaps.SqliteMigrationPlanner.Catalogue;

namespace Neemle.OrmLite.Tests.Unit.Gaps.SqliteMigrationPlanner;

public sealed class DropPlanTests
{
    private const string Docs = "s2_docs";

    private const string Refs = "s2_refs";

    private static readonly object?[] DocsTable = Table(Docs, "CREATE TABLE s2_docs (id, code, note)");

    private static readonly object?[] RefsTable = Table(Refs, "CREATE TABLE s2_refs (doc)");

    private static DropColumn Code(bool ifExists = false) => new(Docs, "code", ifExists);

    private static ScriptedSqlite WithColumns() =>
        new ScriptedSqlite().Read(Columns(Docs), Column("id", 1), Column("code"), Column("note"));

    [Fact(DisplayName = "dropping a column that is not there plans nothing when it may be absent")]
    public async Task An_absent_column_that_may_be_absent_plans_nothing()
    {
        var database = new ScriptedSqlite().Read(Columns(Docs), Column("id", 1));

        Assert.Empty(await Planning.PlanAsync(database, Code(ifExists: true)));
    }

    [Fact(DisplayName = "dropping a column that is not there is left to the engine when it must be there")]
    public async Task An_absent_column_that_must_exist_is_left_to_the_engine()
    {
        var database = new ScriptedSqlite().Read(Columns(Docs), Column("id", 1));

        Assert.Equal(["ALTER TABLE \"s2_docs\" DROP COLUMN \"code\""], await Planning.PlanAsync(database, Code()));
    }

    private static void AssertBound(string reason, Exception refusal) =>
        Assert.Equal(
            $"column 'code' of table 's2_docs' {reason}; SQLite cannot drop it implicitly as PostgreSQL does, "
            + "so drop that constraint first.",
            refusal.Message);

    [Fact(DisplayName = "a column of the primary key is not dropped")]
    public async Task A_key_column_is_bound()
    {
        var database = new ScriptedSqlite().Read(Columns(Docs), Column("CODE", 1));

        AssertBound("belongs to the primary key", await Planning.RefusedAsync<NotSupportedException>(database, Code()));
    }

    [Fact(DisplayName = "a column of a unique constraint is not dropped, whatever its explicit indexes hold")]
    public async Task A_unique_column_is_bound()
    {
        var database = WithColumns()
            .Read(Indexes(Docs), Listed("ix_code"), Listed("sqlite_autoindex_s2_docs_1", true, "u"))
            .Read(Members("sqlite_autoindex_s2_docs_1"), Member(null), Member("note"), Member("Code"));

        AssertBound("belongs to a unique constraint", await Planning.RefusedAsync<NotSupportedException>(database, Code()));
    }

    [Fact(DisplayName = "a column of a foreign key of its own table is not dropped")]
    public async Task A_referencing_column_is_bound()
    {
        var database = WithColumns()
            .Read(Indexes(Docs))
            .Read(Schema, DocsTable)
            .Read(KeysOf(Docs), Reference("s2_other", "Code", "id"));

        AssertBound("takes part in a foreign key", await Planning.RefusedAsync<NotSupportedException>(database, Code()));
    }

    [Fact(DisplayName = "a column that a foreign key of another table references is not dropped")]
    public async Task A_referenced_column_is_bound()
    {
        var database = WithColumns()
            .Read(Indexes(Docs))
            .Read(Schema, DocsTable, RefsTable)
            .Read(KeysOf(Docs))
            .Read(KeysOf(Refs), Reference("S2_DOCS", "doc", "CODE"));

        AssertBound("takes part in a foreign key", await Planning.RefusedAsync<NotSupportedException>(database, Code()));
    }

    // The three keys of s2_refs name s2_docs by its primary key, by another column and another table by the column name.
    private static ScriptedSqlite Unbound(params object?[][] schema) => WithColumns()
        .Read(Indexes(Docs), Listed("ix_code"))
        .Read(Schema, schema)
        .Read(KeysOf(Docs), Reference(Refs, "note", "doc"))
        .Read(KeysOf(Refs), Reference(Docs, "doc", null), Reference(Docs, "doc", "id"), Reference("s2_other", "doc", "code"));

    [Fact(DisplayName = "a free column goes after the indexes that name it in their keys or predicate, and its marker after it")]
    public async Task A_free_column_takes_its_indexes_and_its_marker()
    {
        object?[][] schema =
        [
            DocsTable, RefsTable,
            IndexObject("ix_other", Docs, "CREATE INDEX ix_other ON s2_docs (note)"),
            IndexObject("ix_code", Docs, "CREATE INDEX ix_code ON s2_docs (code)"),
            IndexObject("ix_where", Docs, "CREATE INDEX ix_where ON s2_docs (note) WHERE code IS NOT NULL"),
        ];
        var marked = new object?[][] { DocsTable, MarkerTable() };
        var database = Unbound(schema)
            .Read(Schema, schema)
            .Read(Schema, schema)
            .Read(
                Indexes(Docs),
                Listed("ix_other"),
                Listed("ix_code"),
                Listed("ix_where", partial: true),
                Listed("sqlite_autoindex_s2_docs_1", true, "pk"))
            .Read(Terms("ix_other"), Term(0, "note"))
            .Read(Terms("ix_code"), Term(0, "code"), Term(1, null), Term(2, null, key: false))
            .Read(Terms("ix_where"), Term(0, "note"))
            .Read(Schema, marked)
            .Read(Marker("column:s2_docs.code"), ["kept"]);

        var plan = await Planning.PlanAsync(database, Code());

        Assert.Equal(
            [
                "DROP INDEX \"ix_code\"",
                "DROP INDEX \"ix_where\"",
                "ALTER TABLE \"s2_docs\" DROP COLUMN \"code\"",
                Forget("column:s2_docs.code"),
            ],
            plan);
    }

    [Theory(DisplayName = "a dropped table takes the soft-delete marker kept under its name, if there is one")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_dropped_table_takes_its_marker(bool marked)
    {
        var database = new ScriptedSqlite();
        if (marked)
            database.Read(Schema, MarkerTable()).Read(Marker("column:s2_docs.deleted_at"), ["0100"]);
        else database.Read(Schema, DocsTable);

        var plan = await Planning.PlanAsync(database, new DropTable(Docs));

        string[] expected = marked
            ? ["DROP TABLE IF EXISTS \"s2_docs\"", Forget("column:s2_docs.deleted_at")]
            : ["DROP TABLE IF EXISTS \"s2_docs\""];
        Assert.Equal(expected, plan);
    }

    [Fact(DisplayName = "a dropped index takes its marker")]
    public async Task A_dropped_index_takes_its_marker()
    {
        var database = new ScriptedSqlite()
            .Read(Schema, MarkerTable()).Read(Marker("index:ix_live"), ["0100"]);

        Assert.Equal(
            ["DROP INDEX IF EXISTS \"ix_live\"", Forget("index:ix_live")],
            await Planning.PlanAsync(database, new DropIndex("ix_live")));
    }

    [Fact(DisplayName = "a dropped view takes its marker")]
    public async Task A_dropped_view_takes_its_marker()
    {
        var database = new ScriptedSqlite()
            .Read(Schema, MarkerTable()).Read(Marker("view:s2_view"), ["hash"]);

        Assert.Equal(
            ["DROP VIEW IF EXISTS \"s2_view\"", Forget("view:s2_view")],
            await Planning.PlanAsync(database, new DropView("s2_view")));
    }

    [Fact(DisplayName = "an index without a marker row is only dropped")]
    public async Task An_index_without_a_marker_is_only_dropped()
    {
        var database = new ScriptedSqlite().Read(Schema, MarkerTable()).Read(Marker("index:ix_plain"));

        Assert.Equal(["DROP INDEX IF EXISTS \"ix_plain\""], await Planning.PlanAsync(database, new DropIndex("ix_plain")));
    }

    [Fact(DisplayName = "a trigger of the table is dropped from the main schema")]
    public async Task A_trigger_is_dropped_from_the_main_schema()
    {
        var database = new ScriptedSqlite().Read(Schema, Trigger("s2_trigger", Docs, "CREATE TRIGGER s2_trigger"));

        Assert.Equal(
            ["DROP TRIGGER IF EXISTS \"main\".\"s2_trigger\""],
            await Planning.PlanAsync(database, new DropTrigger(Docs, "S2_TRIGGER")));
    }

    private static ScriptedSqlite WithTriggerElsewhere() => new ScriptedSqlite().Read(
        Schema,
        Trigger("s2_trigger", "s2_other", "CREATE TRIGGER s2_trigger AFTER INSERT ON s2_other BEGIN SELECT 1; END"));

    [Fact(DisplayName = "a guarded drop leaves the same-named trigger of another table")]
    public async Task A_trigger_of_another_table_is_left() =>
        Assert.Empty(await Planning.PlanAsync(WithTriggerElsewhere(), new DropTrigger(Docs, "s2_trigger")));

    [Fact(DisplayName = "a plain drop of a trigger that only another table has is refused")]
    public async Task A_trigger_of_another_table_is_not_dropped()
    {
        var refusal = await Planning.RefusedAsync<InvalidOperationException>(
            WithTriggerElsewhere(), new DropTrigger(Docs, "s2_trigger", false));

        Assert.Equal("table 's2_docs' has no trigger named 's2_trigger'.", refusal.Message);
    }

    private const string Query = "CREATE VIEW \"s2_view\" AS SELECT \"id\" FROM \"s2_docs\"";

    [Theory(DisplayName = "a view is created, or dropped and created when it replaces one, and its marker written")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_view_is_created_or_replaced(bool replace)
    {
        var view = new CreateView("s2_view", new Select([new ColumnRef("id")], new TableRef(Docs)), replace);
        var marker = ViewDefinitions.Marker(SqliteProvider.Instance, view with { Replace = false });
        var database = new ScriptedSqlite();

        var plan = await Planning.PlanAsync(database, view);

        string[] drop = replace ? ["DROP VIEW IF EXISTS \"s2_view\""] : [];
        Assert.Equal([.. drop, Query, .. Remember("view:s2_view", marker)], plan);
        Assert.Empty(database.Sent);
    }
}
