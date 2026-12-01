// §803 FULL proposal (ORML-292, FULL, round 2); placed unchanged except that the second test of the proposal, which the item
// refused (it asserts the driver exception AC1 replaces), is left out.
using Microsoft.Data.Sqlite;
using Neemle.OrmLite.Generated;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Tests.Integration.Model;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.WriteModel;

public sealed class ConstraintConsumerAttackTests(SqliteEngine engine)
    : EngineTests<SqliteEngine>(engine)
{
    [SkippableFact]
    public async Task Duplicate_row_value_does_not_enter_outer_message()
    {
        var db = Db;
        await using (var connection = Engine.Raw())
        {
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText =
                "CREATE TABLE cv_security_probe " +
                "(id bigint PRIMARY KEY, code text NOT NULL UNIQUE)";
            await command.ExecuteNonQueryAsync();
        }

        var descriptor = EntityDescriptor
            .Of("CvSecurityProbe", "cv_security_probe", false)
            .Property("Id", "id", ColumnType.Int64, false, true)
            .Property("Code", "code", ColumnType.Text, false, false);

        var secret = "private-" + Guid.NewGuid().ToString("N");
        await OrmExec.InsertAsync(db, descriptor, [1L, secret]);

        var error = await Assert.ThrowsAsync<ConstraintViolationException>(
            () => OrmExec.InsertAsync(db, descriptor, [2L, secret]));

        Assert.DoesNotContain(secret, error.Message, StringComparison.Ordinal);
        Assert.IsType<SqliteException>(error.InnerException);
    }
}
