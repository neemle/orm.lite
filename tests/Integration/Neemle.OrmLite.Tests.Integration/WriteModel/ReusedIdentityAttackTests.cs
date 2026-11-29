// §803 FULL proposal (ORML-119/120/121/127, FULL, round 1); placed unchanged except mechanical fixes for QA execution.
using System.Threading.Tasks;
using Neemle.OrmLite;
using Neemle.OrmLite.Generated;
using Neemle.OrmLite.Tests.Integration.Model;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.WriteModel;

public sealed class ReusedIdentityAttackTests(SqliteEngine engine)
    : IClassFixture<SqliteEngine>
{
    [Fact]
    public async Task Deleted_entity_reader_must_not_overwrite_replacement()
    {
        var db = engine.Db;
        var original = new ReusedIdentityDoc { Title = "original" };
        await ReusedIdentityDocOrm.InsertAsync(db, original);

        var stale = (await ReusedIdentityDocOrm.GetAsync(
            db, original.Id))!;

        await ReusedIdentityDocOrm.DeleteAsync(
            db, original.Id, original.Version);

        var replacement = new ReusedIdentityDoc { Title = "replacement" };
        await ReusedIdentityDocOrm.InsertAsync(db, replacement);

        stale.Title = "stale overwrite";
        await Assert.ThrowsAsync<OptimisticConcurrencyException>(() =>
            ReusedIdentityDocOrm.UpdateAsync(db, stale));

        Assert.Equal("replacement",
            (await ReusedIdentityDocOrm.GetAsync(
                db, replacement.Id))!.Title);
    }
}
