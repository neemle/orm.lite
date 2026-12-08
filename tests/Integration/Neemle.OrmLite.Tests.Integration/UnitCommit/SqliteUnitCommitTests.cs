using System.Data.Common;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Tests.Integration.WriteModel;

namespace Neemle.OrmLite.Tests.Integration.UnitCommit;

/// <summary>
/// ORML-419 AC1 on a real SQLite: a failed statement does not abort the transaction there, so a unit that caught it
/// still commits what it wrote before and CommitAsync does not throw.
/// </summary>
public sealed class SqliteUnitCommitTests(SqliteEngine engine) : EngineTests<SqliteEngine>(engine)
{
    private static async Task RunAsync(UnitOfWork unit, string sql)
    {
        await using var command = unit.Connection.CreateCommand();
        command.Transaction = unit.Transaction;
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync();
    }

    [SkippableFact(DisplayName = "ORML-419 AC1 on SQLite a unit that caught a failed statement commits what it wrote before")]
    public async Task A_failed_statement_does_not_stop_the_commit()
    {
        var db = Db;
        await using (var raw = Engine.Raw())
        {
            await raw.OpenAsync();
            await using var create = raw.CreateCommand();
            create.CommandText = "CREATE TABLE IF NOT EXISTS uc_items (id bigint PRIMARY KEY)";
            await create.ExecuteNonQueryAsync();
        }

        await using (var unit = await UnitOfWork.BeginAsync(db))
        {
            await RunAsync(unit, "INSERT INTO uc_items (id) VALUES (419)");
            await Assert.ThrowsAnyAsync<DbException>(() => unit.ExecuteAsync(
                new Delete(new TableRef("uc_missing_table"), new Where([new Compare(CompareOp.Equal, new ColumnRef("id"), new Param(0, 1L, "id"))]))));

            await unit.CommitAsync();

            Assert.True(unit.Committed);
        }

        Assert.Equal(1, await Engine.ScalarAsync("SELECT COUNT(*) FROM uc_items WHERE id = 419"));
    }
}
