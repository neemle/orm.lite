using System.Data;
using System.Data.Common;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Sqlite;
using Neemle.OrmLite.Tests.Unit.Doubles;

namespace Neemle.OrmLite.Tests.Unit.WriteModel;

/// <summary>
/// ORML-120 (QA round 3, F20): the SQLite plan that rebuilds an AUTOINCREMENT table hands the copy the original's
/// high-water mark in sqlite_sequence before any row is copied, so a key deleted before the rebuild is not handed out
/// again. The catalog answers come from a scripted database; the plan is read, not run.
/// </summary>
public sealed class RebuildSequenceTests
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

    private static DataTable Columns() => FakeDatabase.Rows(
        [("cid", 0L), ("name", "id"), ("type", "integer"), ("notnull", 1L), ("dflt_value", null), ("pk", 1L), ("hidden", 0L)],
        [("cid", 1L), ("name", "note"), ("type", "text"), ("notnull", 0L), ("dflt_value", null), ("pk", 0L), ("hidden", 0L)]);

    [Theory(DisplayName = "AC-120-01 a rebuild of an AUTOINCREMENT table keeps its sqlite_sequence high-water mark; a plain table has none to keep")]
    [InlineData("\"id\" integer NOT NULL PRIMARY KEY AUTOINCREMENT", true)]
    [InlineData("\"id\" integer NOT NULL PRIMARY KEY", false)]
    public async Task A_rebuild_keeps_the_sequence(string key, bool kept)
    {
        var sql = "CREATE TABLE \"it's\" (" + key + ", \"note\" text)";
        var store = new FakeDatabase()
            .Answer(1)
            .Answer(Columns())
            .Answer(FakeDatabase.Rows([("type", "table"), ("name", "it's"), ("tbl_name", "it's"), ("sql", sql)]))
            .Answer(Columns());
        await using var connection = new FakeConnection(store);
        var added = new AddColumn("it's", new ColumnDef("created", new TypeRef(ColumnType.Timestamp), true, false, Defaults.Now));

        await using var unit = await SqliteProvider.Instance.Planner.BeginUnitAsync(connection, [added], CancellationToken.None);
        var plan = (await unit.PlanAsync(added, new Transaction(connection), CancellationToken.None)).Select(s => s.Text).ToList();

        var keep = "INSERT INTO \"sqlite_sequence\" (\"name\", \"seq\") SELECT 'it''s__orm_rebuild', \"seq\" FROM \"sqlite_sequence\" WHERE \"name\" = 'it''s'";
        Assert.Equal(kept, plan.Contains(keep));
        if (kept)
        {
            // After the copy is created, before any row is copied into it.
            Assert.StartsWith("CREATE TABLE", plan[plan.IndexOf(keep) - 1], StringComparison.Ordinal);
            Assert.StartsWith("INSERT INTO \"it's__orm_rebuild\"", plan[plan.IndexOf(keep) + 1], StringComparison.Ordinal);
        }
    }
}
