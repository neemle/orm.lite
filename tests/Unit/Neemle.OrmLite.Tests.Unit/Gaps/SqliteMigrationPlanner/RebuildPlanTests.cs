using Neemle.OrmLite.Nodes;
using static Neemle.OrmLite.Tests.Unit.Gaps.SqliteMigrationPlanner.Catalogue;

namespace Neemle.OrmLite.Tests.Unit.Gaps.SqliteMigrationPlanner;

public sealed class RebuildPlanTests
{
    private const string Docs = "s2_docs";

    private const string Copy = "s2_docs__orm_rebuild";

    private const string Sql = "CREATE TABLE s2_docs (id integer PRIMARY KEY, v integer)";

    private static readonly object?[] DocsTable = Table(Docs, Sql);

    private const string DropDocs = "DROP TABLE IF EXISTS \"s2_docs\"";

    private const string RenameCopy = "ALTER TABLE \"s2_docs__orm_rebuild\" RENAME TO \"s2_docs\"";

    private static string Create(string definitions) => $"CREATE TABLE \"{Copy}\" ({definitions})";

    private const string CopyRows =
        "INSERT INTO \"s2_docs__orm_rebuild\" (\"id\", \"v\") SELECT \"id\", \"v\" FROM \"s2_docs\"";

    private static string[] Rebuilt(string definitions) =>
        [Create(definitions), CopyRows, DropDocs, RenameCopy];

    private static NodeList Cols(params string[] names) => NodeList.Of(names.Select(n => (Node)new ColumnRef(n)));

    private static AddConstraint Unique(bool ifNotExists = false) =>
        new(Docs, new UniqueDef("uq", Cols("v"))) { IfNotExists = ifNotExists };

    private const string WithUnique = "id integer PRIMARY KEY, v integer, CONSTRAINT \"uq\" UNIQUE (\"v\")";

    private static ScriptedSqlite Enforced() => new ScriptedSqlite().Run(EnforcementOff);

    private static ScriptedSqlite Reading(ScriptedSqlite database, params object?[][] schema) => database
        .Read(Schema, schema)
        .Read(Columns(Docs), Column("id", 1), Column("v"));

    [Fact(DisplayName = "a constraint is added by a copy of the table that declares it, renamed into place")]
    public async Task A_constraint_is_added_by_a_rebuild()
    {
        var database = Reading(Enforced(), DocsTable).Run(EnforcementOn);

        Assert.Equal(Rebuilt(WithUnique), await Planning.PlanAsync(database, Unique()));
    }

    [Fact(DisplayName = "a guarded add of an absent constraint rebuilds the table")]
    public async Task A_guarded_add_of_an_absent_constraint_rebuilds()
    {
        var database = Reading(Enforced().ReadBound(SchemaOfOneTable, "p0", Docs, DocsTable), DocsTable)
            .Run(EnforcementOn);

        Assert.Equal(Rebuilt(WithUnique), await Planning.PlanAsync(database, Unique(ifNotExists: true)));
    }

    [Fact(DisplayName = "a guarded add of a name the table holds plans nothing")]
    public async Task A_guarded_add_of_a_held_name_plans_nothing()
    {
        var held = Table(Docs, "CREATE TABLE s2_docs (id integer, CONSTRAINT UQ UNIQUE (id))");
        var database = Enforced().ReadBound(SchemaOfOneTable, "p0", Docs, held).Run(EnforcementOn);

        Assert.Empty(await Planning.PlanAsync(database, Unique(ifNotExists: true)));
    }

    [Fact(DisplayName = "a foreign key is added by a rebuild")]
    public async Task A_foreign_key_is_added_by_a_rebuild()
    {
        var database = Reading(Enforced(), DocsTable).Run(EnforcementOn);

        var plan = await Planning.PlanAsync(database, new AddForeignKey("fk", Docs, Cols("v"), "s2_parent", Cols("id")));

        Assert.Equal(
            Rebuilt(
                "id integer PRIMARY KEY, v integer, "
                + "CONSTRAINT \"fk\" FOREIGN KEY (\"v\") REFERENCES \"s2_parent\" (\"id\")"),
            plan);
    }

    private static readonly object?[] Keyed = Table(
        Docs, "CREATE TABLE s2_docs (id integer PRIMARY KEY, v integer, CONSTRAINT fk FOREIGN KEY (v) REFERENCES p (id))");

    [Theory(DisplayName = "a named constraint is dropped by a rebuild without it, guarded or not")]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task A_constraint_is_dropped_by_a_rebuild(bool foreignKey, bool ifExists)
    {
        var database = Enforced();
        if (ifExists) database.Read(Schema, Keyed).ReadBound(SchemaOfOneTable, "p0", Docs, Keyed);
        Reading(database, Keyed).Run(EnforcementOn);
        Node drop = foreignKey
            ? new DropForeignKey("fk", Docs) { IfExists = ifExists }
            : new DropConstraint(Docs, "fk", ifExists);

        Assert.Equal(Rebuilt("id integer PRIMARY KEY, v integer"), await Planning.PlanAsync(database, drop));
    }

    [Theory(DisplayName = "a guarded drop of a constraint the table does not hold plans nothing")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_guarded_drop_of_an_absent_constraint_plans_nothing(bool foreignKey)
    {
        var database = Enforced()
            .Read(Schema, DocsTable)
            .ReadBound(SchemaOfOneTable, "p0", Docs, DocsTable)
            .Run(EnforcementOn);
        Node drop = foreignKey
            ? new DropForeignKey("fk", Docs) { IfExists = true }
            : new DropConstraint(Docs, "fk", true);

        Assert.Empty(await Planning.PlanAsync(database, drop));
    }

    [Fact(DisplayName = "a guarded drop from a table that is not there is the error of the rebuild")]
    public async Task A_guarded_drop_from_an_absent_table_is_refused()
    {
        var database = Enforced().Read(Schema).Read(Schema).Run(EnforcementOn);

        var refusal = await Planning.RefusedAsync<InvalidOperationException>(database, new DropConstraint(Docs, "uq", true));

        Assert.Equal("table 's2_docs' does not exist.", refusal.Message);
    }

    [Fact(DisplayName = "a rebuild whose copy name is taken is refused")]
    public async Task A_taken_copy_name_is_refused()
    {
        var database = Enforced()
            .Read(Schema, DocsTable, Table("S2_DOCS__ORM_REBUILD", "CREATE TABLE x (y)"))
            .Run(EnforcementOn);

        var refusal = await Planning.RefusedAsync<InvalidOperationException>(database, Unique());

        Assert.Equal(
            "table 's2_docs__orm_rebuild' already exists, so the rebuild of 's2_docs' has nowhere to copy to.",
            refusal.Message);
    }

    [Fact(DisplayName = "a rebuild of an AUTOINCREMENT table hands the copy its sequence before any row")]
    public async Task An_autoincrement_table_keeps_its_sequence()
    {
        var table = Table(Docs, "CREATE TABLE s2_docs (id integer PRIMARY KEY AUTOINCREMENT, v integer)");
        var database = Reading(Enforced(), table).Run(EnforcementOn);

        var plan = await Planning.PlanAsync(database, Unique());

        Assert.Equal(
            [
                Create("id integer PRIMARY KEY AUTOINCREMENT, v integer, CONSTRAINT \"uq\" UNIQUE (\"v\")"),
                "INSERT INTO \"sqlite_sequence\" (\"name\", \"seq\") SELECT 's2_docs__orm_rebuild', \"seq\" "
                + "FROM \"sqlite_sequence\" WHERE \"name\" = 's2_docs'",
                CopyRows,
                DropDocs,
                RenameCopy,
            ],
            plan);
    }

    private static AddColumn Added(bool nullable, bool ifNotExists) =>
        new(Docs, new ColumnDef("c", new TypeRef(ColumnType.Text), nullable), ifNotExists);

    [Theory(DisplayName = "a column SQLite can add is added in place, unless it may be there and is")]
    [InlineData(false, false, true)]
    [InlineData(false, true, true)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    public async Task A_nullable_column_is_added_in_place(bool ifNotExists, bool present, bool planned)
    {
        var database = new ScriptedSqlite().Read(Columns(Docs), Column("id", 1), Column(present ? "C" : "v"));

        var plan = await Planning.PlanAsync(database, Added(true, ifNotExists));

        string[] expected = planned ? ["ALTER TABLE \"s2_docs\" ADD COLUMN \"c\" text"] : [];
        Assert.Equal(expected, plan);
    }

    [Fact(DisplayName = "a column SQLite cannot add is added after the last column by a rebuild that copies the old ones")]
    public async Task A_required_column_is_added_by_a_rebuild()
    {
        var database = Reading(Enforced().Read(Columns(Docs), Column("id", 1), Column("v")), DocsTable).Run(EnforcementOn);

        Assert.Equal(
            Rebuilt("id integer PRIMARY KEY, v integer, \"c\" text NOT NULL"),
            await Planning.PlanAsync(database, Added(false, ifNotExists: true)));
    }

    [Fact(DisplayName = "a rebuild takes apart views and the triggers that depend on them, and puts everything back in order")]
    public async Task A_rebuild_keeps_indexes_views_and_triggers()
    {
        const string IndexSql = "CREATE INDEX ix ON s2_docs (v)";
        const string OwnSql = "CREATE TRIGGER t_own AFTER INSERT ON s2_docs BEGIN SELECT 1; END";
        const string ViewSql = "CREATE VIEW s2_view AS SELECT v FROM s2_docs";
        const string OnViewSql = "CREATE TRIGGER t_view INSTEAD OF INSERT ON s2_view BEGIN SELECT 1; END";
        const string NamingViewSql = "CREATE TRIGGER t_reads AFTER INSERT ON s2_other BEGIN SELECT v FROM s2_view; END";
        const string NamingTableSql = "CREATE TRIGGER t_writes AFTER INSERT ON s2_other BEGIN DELETE FROM s2_docs; END";
        const string ElsewhereSql = "CREATE TRIGGER t_apart AFTER INSERT ON s2_other BEGIN SELECT 1; END";
        var database = Reading(
                Enforced(),
                DocsTable,
                IndexObject("ix", Docs, IndexSql),
                Trigger("t_own", Docs, OwnSql),
                View("s2_view", ViewSql),
                Trigger("t_view", "s2_view", OnViewSql),
                Trigger("t_reads", "s2_other", NamingViewSql),
                Trigger("t_writes", "s2_other", NamingTableSql),
                Trigger("t_apart", "s2_other", ElsewhereSql))
            .Run(EnforcementOn);

        var plan = await Planning.PlanAsync(database, Unique());

        Assert.Equal(
            [
                "DROP TRIGGER IF EXISTS \"t_view\"",
                "DROP TRIGGER IF EXISTS \"t_reads\"",
                "DROP TRIGGER IF EXISTS \"t_writes\"",
                "DROP VIEW IF EXISTS \"s2_view\"",
                .. Rebuilt(WithUnique),
                IndexSql,
                ViewSql,
                OwnSql,
                OnViewSql,
                NamingViewSql,
                NamingTableSql,
            ],
            plan);
    }

    [Fact(DisplayName = "a conversion of a key of a table that is not there plans nothing")]
    public async Task A_conversion_on_an_absent_table_plans_nothing()
    {
        var database = Enforced().Read(Schema).Run(EnforcementOn);
        var convert = new ConvertForeignKeyAction(
            Docs, "fk", Cols("v"), "s2_parent", Cols("id"),
            ReferentialAction.Cascade, ReferentialAction.NoAction, ReferentialAction.NoAction);

        Assert.Empty(await Planning.PlanAsync(database, convert));
    }

    [Fact(DisplayName = "a column change that alters no stored text plans nothing and copies nothing")]
    public async Task An_unchanged_column_plans_nothing()
    {
        var database = Enforced()
            .Read(Columns(Docs), Column("id", 1), Column("v"))
            .Read(Schema, DocsTable)
            .Run(EnforcementOn);

        Assert.Empty(await Planning.PlanAsync(database, new AlterColumn(Docs, "v", Nullable: true)));
    }
}
