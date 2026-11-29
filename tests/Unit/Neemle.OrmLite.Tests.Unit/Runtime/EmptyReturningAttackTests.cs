// §803 FULL proposal (ORML-119/120/121/127, FULL, round 1); placed unchanged except mechanical fixes for QA execution.
using System.Threading.Tasks;
using Neemle.OrmLite;
using Neemle.OrmLite.Tests.Unit.Doubles;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.Runtime;

public sealed class EmptyReturningAttackTests
{
    private sealed class Counter
    {
        public long Id { get; set; }
        public string Name { get; set; } = "";
    }

    [Fact]
    public async Task Missing_returned_key_must_not_become_zero()
    {
        var store = new FakeDatabase().Answer(null);
        await using var db = store.Context();
        var entity = new Counter { Id = 123, Name = "suppressed" };

        var error = await Record.ExceptionAsync(() =>
            OrmExec.InsertEntityAsync(
                db,
                Shapes.Counter(),
                entity,
                e => [e.Id, e.Name],
                (e, key) => e.Id = key));

        Assert.NotNull(error);
        Assert.Equal(123L, entity.Id);
    }
}
