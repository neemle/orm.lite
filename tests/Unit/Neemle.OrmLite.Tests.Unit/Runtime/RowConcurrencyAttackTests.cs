// §803 FULL proposal (ORML-119/120/121/127, FULL, round 1); placed unchanged except mechanical fixes for QA execution.
using System;
using System.Threading.Tasks;
using Neemle.OrmLite;
using Neemle.OrmLite.Tests.Unit.Doubles;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Runtime;

public sealed class RowConcurrencyAttackTests
{
    [Fact]
    public async Task Stale_row_update_must_report_a_conflict()
    {
        var store = new FakeDatabase().Answer(0);
        await using var db = store.Context();

        await Assert.ThrowsAsync<OptimisticConcurrencyException>(() =>
            OrmExec.UpdateAsync(
                db, Shapes.Doc(), [Guid.NewGuid(), 1L, "stale"]));
    }

    [Fact]
    public async Task Versionless_row_delete_must_be_refused_before_SQL()
    {
        var store = new FakeDatabase().Answer(1);
        await using var db = store.Context();

        var error = await Record.ExceptionAsync(() =>
            OrmExec.DeleteAsync(db, Shapes.Doc(), Guid.NewGuid()));

        Assert.Empty(store.Executed);
        Assert.NotNull(error);
        Assert.Contains(
            "version", error!.Message, StringComparison.OrdinalIgnoreCase);
    }
}
