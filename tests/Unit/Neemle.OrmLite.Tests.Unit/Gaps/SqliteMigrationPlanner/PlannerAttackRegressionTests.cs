using Neemle.OrmLite.Nodes;
using static Neemle.OrmLite.Tests.Unit.Gaps.SqliteMigrationPlanner.Catalogue;

namespace Neemle.OrmLite.Tests.Unit.Gaps.SqliteMigrationPlanner;

public sealed class PlannerAttackRegressionTests
{
    private const string Docs = "s2_docs";

    private static readonly object?[] DocsTable = Table(
        Docs,
        "CREATE TABLE s2_docs (id integer PRIMARY KEY, name text)");

    private static ReconcileIndex OnName() =>
        new(
            new CreateIndex("ix", Docs, [new ColumnRef("name")]),
            [new ColumnRef("name")],
            null);

    // F-SEC-01
    [Fact]
    public async Task A_failed_enforcement_restore_is_observable()
    {
        var failure = new ScriptedDbException("busy");
        var database = new ScriptedSqlite()
            .Run(EnforcementOff)
            .Fail(EnforcementOn, failure);

        var unit = await Planning.Planner.BeginUnitAsync(
            database,
            [new DropConstraint(Docs, "uq")],
            CancellationToken.None);

        var thrown = await Record.ExceptionAsync(
            async () => await unit.DisposeAsync());

        database.Done();

        Assert.Same(failure, thrown);
    }

    // F-SEC-02
    [Fact]
    public async Task Reconciliation_refuses_an_index_of_another_table()
    {
        object?[][] schema =
        [
            DocsTable,
            Table(
                "s2_other",
                "CREATE TABLE s2_other (name text)"),
            IndexObject(
                "ix",
                "s2_other",
                "CREATE UNIQUE INDEX ix ON s2_other (name)"),
        ];

        var database = new ScriptedSqlite()
            .Read(Schema, schema)
            .Read(Columns(Docs), Column("id", 1), Column("name"))
            .MayRead(Schema, schema);

        var thrown = await Record.ExceptionAsync(async () =>
        {
            await Planning.PlanAsync(database, OnName());
        });

        database.Done();

        Assert.IsType<InvalidOperationException>(thrown);
    }

    // F-SPD-01
    [Fact]
    public async Task One_plain_reconciliation_reads_the_schema_once()
    {
        var database = new ScriptedSqlite()
            .Read(Schema, DocsTable)
            .Read(Columns(Docs), Column("id", 1), Column("name"))
            .MayRead(Schema, DocsTable);

        var plan = await Planning.PlanAsync(database, OnName());

        Assert.Single(plan);
        Assert.Single(database.Sent, text => text == Schema);
    }

    // F-SIZ-01
    [Fact]
    public async Task Removing_a_soft_column_deletes_its_marker_once()
    {
        const string key = "column:s2_docs.deleted_at";

        const string count =
            "SELECT count(*) FROM \"s2_docs\" "
            + "WHERE \"deleted_at\" IS NOT NULL";

        const string drop =
            "ALTER TABLE \"s2_docs\" DROP COLUMN \"deleted_at\"";

        object?[][] schema =
        [
            Table(
                Docs,
                "CREATE TABLE s2_docs "
                + "(id integer PRIMARY KEY, deleted_at text)"),
            Table(
                "orm_object_markers",
                "CREATE TABLE orm_object_markers "
                + "(object_key text NOT NULL PRIMARY KEY, "
                + "marker text NOT NULL)"),
        ];

        var database = new ScriptedSqlite()
            .Read(Columns(Docs), Column("id", 1), Column("deleted_at"))
            .Read(Schema, schema)
            .Read(Marker(key), ["0100"])
            .Read(count, [0L])
            .Read(Columns(Docs), Column("id", 1), Column("deleted_at"))
            .Read(Indexes(Docs))
            .Read(Schema, schema)
            .Read(KeysOf(Docs))
            .Read(KeysOf("orm_object_markers"))
            .Read(Schema, schema)
            .Read(Schema, schema)
            .Read(Indexes(Docs))
            .Read(Schema, schema)
            .Read(Marker(key), ["0100"])
            .MayRead(Schema, schema)
            .MayRead(Marker(key), ["0100"]);

        var operation = new SoftDeleteColumn(Docs, "0100", true);

        var plan = await Planning.PlanAsync(database, operation);

        Assert.Equal([drop, Forget(key)], plan);
    }
}
