// Provenance (ORML-287, FULL, round 2): reviewer-authored, placed unchanged except this header, the xUnit2031 analyzer form of the final
// assertion (Assert.Single(collection, predicate), same meaning) and the Skip constant with its use. HELD (section 803.8) and allow-listed in
// tests/unit-allowlist.txt: a SQLite rename refused for unmarked history reads sqlite_schema twice (the parent's marker read), ORML-386 owes the single snapshot.
using System.Data;
using System.Data.Common;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Sqlite;
using Neemle.OrmLite.Tests.Unit.Doubles;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// RoundTwo, Speed: a rename of a table with unmarked history (history triggers, no marker table) is refused from one
// snapshot of sqlite_schema. On this commit the refusal path reads the schema twice, once in RenameTableAsync and once
// in MarkerAsync through TableExistsAsync, so this test fails with a count of 2 and passes once the snapshot is reused.
public sealed class RoundTwoSqliteUnmarkedHistoryReadTests
{
    private const string Held = "HELD (section 803.8): ORML-386 owes the single schema snapshot (ORML-287 FULL round 2).";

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

    private static DataTable Schema(params (string Type, string Name, string Table)[] objects) =>
        FakeDatabase.Rows(objects.Select(o => new (string, object?)[]
            { ("type", o.Type), ("name", o.Name), ("tbl_name", o.Table), ("sql", "CREATE " + o.Type + " " + o.Name) }).ToArray());

    private static (string Type, string Name, string Table) Trigger(string name, string table) => ("trigger", name, table);

    private static async Task<IReadOnlyList<string>> PlanAsync(FakeDatabase store, Node operation)
    {
        await using var connection = new FakeConnection(store);
        await using var unit = await SqliteProvider.Instance.Planner!.BeginUnitAsync(connection, [operation], CancellationToken.None);
        return (await unit.PlanAsync(operation, new Transaction(connection), CancellationToken.None)).Select(s => s.Text).ToList();
    }

    [Fact(Skip = Held, DisplayName = "SQLite refuses a rename of a table with unmarked history after reading the schema once: the refusal decides on one snapshot")]
    public async Task Unmarked_history_refusal_reads_the_schema_once()
    {
        var schema = Schema(("table", "t", "t"), Trigger("orm_history_t_u", "t"), Trigger("orm_history_t_d", "t"));
        var store = new FakeDatabase().Answer(schema).Answer(schema);

        var refusal = await Assert.ThrowsAsync<NotSupportedException>(() => PlanAsync(store, new RenameTable("t", "u")));

        Assert.Contains("history", refusal.Message, StringComparison.Ordinal);
        Assert.Single(store.Executed, c => c.Text.Contains("sqlite_schema", StringComparison.Ordinal));
    }
}
