// §803 FULL proposal (ORML-119/120/121/127, FULL pass 2, round 1); placed unchanged except mechanical fixes for QA execution.
using System.Threading.Tasks;
using Neemle.OrmLite;
using Neemle.OrmLite.Generated;
using Neemle.OrmLite.Tests.Integration.Model;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.WriteModel;

public sealed class OrphanVersionFreshAttackTests(SqliteEngine engine)
    : IClassFixture<SqliteEngine>
{
    [Fact]
    public async Task Orphan_update_must_not_overwrite_a_newer_version()
    {
        var db = engine.Db;
        await ReviewOrphanOwnerOrm.InsertAsync(
            db, new ReviewOrphanOwner { Id = 1 });

        var current = new ReviewOrphanDoc
        {
            Id = 1,
            OwnerId = 1,
            Title = "original"
        };
        await ReviewOrphanDocOrm.InsertAsync(db, current);

        var stale = new ReviewOrphanDoc
        {
            Id = current.Id,
            OwnerId = current.OwnerId,
            Version = current.Version,
            Title = "stale"
        };

        current.Title = "winner";
        await ReviewOrphanDocOrm.UpdateAsync(db, current);
        Assert.Equal(2L, current.Version);

        try
        {
            var relation = OrphanCollections.Relation<
                ReviewOrphanOwner, ReviewOrphanDoc, long, long>("Docs");

            await using var replacement = await OrphanCollections.BeginAsync(
                db,
                relation,
                1L,
                new OrphanOptions(
                    new OrphanLimits(10, 10, 10, 10, 100),
                    OrphanMode.Delete));

            await replacement.ApplyAsync(
                new OrphanReplacementRequest<ReviewOrphanDoc, long>(
                    [stale.Id],
                    OrphanPresentWrites<ReviewOrphanDoc>.None.Update(stale)));
        }
        catch (OrphanException error)
            when (error.Error == OrphanError.UnsupportedMapping)
        {
            // Refusing this unsupported combination is acceptable.
        }

        Assert.Equal(
            "winner",
            await engine.TextAsync(
                "SELECT title FROM review_orphan_docs WHERE id = 1"));
        Assert.Equal(
            2L,
            await engine.ScalarAsync(
                "SELECT version FROM review_orphan_docs WHERE id = 1"));
    }
}
