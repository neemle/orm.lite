// §803 FULL proposal (ORML-119/120/121/127, FULL pass 3, round 1); placed unchanged except mechanical fixes for QA execution.
using System;
using System.Threading.Tasks;
using Neemle.OrmLite;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Tests.Unit.Doubles;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Runtime;

public sealed class IncompleteCompositeP3Tests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task Invalid_key_declarations_must_refuse_before_SQL(
        bool duplicate, bool update)
    {
        var store = new FakeDatabase().Answer(2);
        await using var db = store.Context();

        var error = await Record.ExceptionAsync(async () =>
        {
            string[] order = duplicate
                ? ["Tenant", "Tenant"]
                : ["Tenant"];

            var descriptor = EntityDescriptor.Of("Row", "p3_rows", true)
                .Property("Tenant", "tenant", ColumnType.Int64, false, true)
                .Property("Id", "id", ColumnType.Int64, false, true)
                .Property("Note", "note", ColumnType.Text, false, false)
                .CompositeKey(order);

            if (update)
            {
                await OrmExec.UpdateAsync(
                    db, descriptor, [7L, 99L, "changed"]);
            }
            else
            {
                object?[] key = duplicate ? [7L, 7L] : [7L];
                await OrmExec.DeleteEntityAsync(db, descriptor, key);
            }
        });

        Assert.NotNull(error);
        Assert.Contains("key", error!.Message,
            StringComparison.OrdinalIgnoreCase);
        Assert.Empty(store.Executed);
    }
}
