using System.Data;
using System.Data.Common;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Sqlite;
using Neemle.OrmLite.Tests.Unit.Doubles;

namespace Neemle.OrmLite.Tests.Unit.StoredObjects;

// ORML-288 on the Unit tier (AC1, AC5): SQLite plans DropTrigger against the catalogue, so only a trigger that sits on
// the stated table is dropped, matched ignoring case, and the statement carries the catalogue's own spelling. The
// catalogue answers come from a scripted database; the plan is read, not run.
public sealed class SqliteDropTriggerPlanTests
{
    private sealed class Transaction(DbConnection connection) : DbTransaction
    {
        public override IsolationLevel IsolationLevel => IsolationLevel.Serializable;

        protected override DbConnection DbConnection => connection;

        public override void Commit()
        {
        }

        public override void Rollback()
        {
        }
    }

    private static DataTable Catalogue(params (string Name, string Table)[] triggers) => FakeDatabase.Rows(
        [new[] { ("type", (object?)"table"), ("name", "orders"), ("tbl_name", "orders"), ("sql", "CREATE TABLE orders (id integer)") },
            .. triggers.Select(t => new[] { ("type", (object?)"trigger"), ("name", (object?)t.Name), ("tbl_name", t.Table), ("sql", "CREATE TRIGGER x") })]);

    private static async Task<List<string>> PlanAsync(Node operation, params (string Name, string Table)[] triggers)
    {
        var store = new FakeDatabase().Answer(Catalogue(triggers));
        await using var connection = new FakeConnection(store);
        await using var unit = await SqliteProvider.Instance.Planner!.BeginUnitAsync(connection, [operation], CancellationToken.None);

        return (await unit.PlanAsync(operation, new Transaction(connection), CancellationToken.None)).Select(s => s.Text).ToList();
    }

    [Fact(DisplayName = "a trigger on the stated table is dropped with the catalogue's spelling of its name")]
    public async Task A_trigger_on_the_stated_table_is_dropped() =>
        Assert.Equal(["DROP TRIGGER IF EXISTS \"main\".\"Tr_Audit\""], await PlanAsync(new DropTrigger("orders", "tr_audit"), ("Tr_Audit", "orders")));

    [Fact(DisplayName = "the table and the trigger match ignoring case, as SQLite folds ASCII case")]
    public async Task The_match_ignores_case() =>
        Assert.Equal(["DROP TRIGGER IF EXISTS \"main\".\"tr_audit\""], await PlanAsync(new DropTrigger("ORDERS", "TR_AUDIT", false), ("tr_audit", "Orders")));

    [Fact(DisplayName = "a trigger of the same name on another table is left alone: a no-op with ifExists, a failure naming table and trigger without")]
    public async Task Another_tables_trigger_is_not_dropped()
    {
        Assert.Empty(await PlanAsync(new DropTrigger("orders", "tr_audit"), ("tr_audit", "other")));

        var refusal = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            PlanAsync(new DropTrigger("orders", "tr_audit", false), ("tr_audit", "other")));
        Assert.Contains("'orders'", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("'tr_audit'", refusal.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "an absent trigger is a no-op with ifExists and a failure without")]
    public async Task An_absent_trigger_follows_ifExists()
    {
        Assert.Empty(await PlanAsync(new DropTrigger("orders", "tr_none")));

        await Assert.ThrowsAsync<InvalidOperationException>(() => PlanAsync(new DropTrigger("orders", "tr_none", false)));
    }

    [Fact(DisplayName = "a DropTrigger inside a Script is planned against the catalogue too")]
    public async Task A_script_plans_its_trigger()
    {
        var script = new Script([new DropTrigger("orders", "tr_audit")]);

        Assert.Equal(["DROP TRIGGER IF EXISTS \"main\".\"tr_audit\""], await PlanAsync(script, ("tr_audit", "orders")));
    }
}
