using System.Data;
using System.Data.Common;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Sqlite;
using Neemle.OrmLite.Tests.Unit.Doubles;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

public sealed class SecondOpinionRenameCatalogReadTests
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

    // New: MINOR, INTRODUCED cost for RenameTable.
    // src/Sqlite/SqliteHistoryPlan.cs:87
    // src/Sqlite/SqliteCatalog.cs:59
    // MarkerAsync's redundant snapshot read is PRE-EXISTING.
    // Smallest fix: reuse the already-read schema snapshot to determine that
    // the marker table is absent. This assertion measures commands, not time.
    [Fact]
    public async Task Unmarked_history_refusal_does_not_read_the_whole_schema_twice()
    {
        var schema = FakeDatabase.Rows(
            [
                ("type", "table"),
                ("name", "t"),
                ("tbl_name", "t"),
                ("sql", "CREATE TABLE t(id TEXT, deleted_at TEXT)"),
            ],
            [
                ("type", "trigger"),
                ("name", "orm_history_t_u"),
                ("tbl_name", "t"),
                ("sql",
                    "CREATE TRIGGER orm_history_t_u AFTER UPDATE ON t BEGIN SELECT 1; END"),
            ]);

        // The marker table is absent from both identical snapshots.
        var store = new FakeDatabase().Answer(schema).Answer(schema);
        await using var connection = new FakeConnection(store);
        var operation = new RenameTable("t", "u");

        await using var unit = await SqliteProvider.Instance.Planner!.BeginUnitAsync(
            connection, [operation], CancellationToken.None);
        await using var transaction = new Transaction(connection);

        var refusal = await Assert.ThrowsAsync<NotSupportedException>(async () =>
        {
            await unit.PlanAsync(operation, transaction, CancellationToken.None);
        });
        Assert.Contains("history", refusal.Message, StringComparison.OrdinalIgnoreCase);

        // HEAD records two full sqlite_master reads.
        var schemaReads = store.Executed.Where(command =>
            command.Text.Contains("\"sqlite_master\"", StringComparison.Ordinal));
        Assert.Single(schemaReads);
    }
}
