using Neemle.OrmLite.Tests.SoftDelete.Fixtures;
using Neemle.OrmLite;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.SoftDelete.CrossEntity;

public sealed class SoftDeleteTOtherPathTests(SoftDeleteDb db) : IClassFixture<SoftDeleteDb>
{
    private static readonly Guid[] BothReferrers = new[] { SoftDeleteDb.ReferrerOfLiveId, SoftDeleteDb.ReferrerOfDeletedId }.Order().ToArray();

    public static TheoryData<string> PathNames => new(TOtherPath.Census.Select(p => p.Name));

    [Theory(DisplayName = "AC1: a soft entity used as TOther executes without its soft-deleted row, and its live row still matches")]
    [MemberData(nameof(PathNames))]
    public async Task A_TOther_path_excludes_the_soft_deleted_row(string path)
    {
        var read = TOtherPath.Census.Single(p => p.Name == path);

        Assert.Equal(read.Live, await read.Run(db));
    }

    [Fact(DisplayName = "AC1 control: the seed holds a referrer of the soft-deleted Other, so a TOther path that kept it would return it")]
    public async Task The_seed_holds_a_referrer_of_the_deleted_other()
    {
        Assert.Equal(BothReferrers, TOtherPath.Ids(await db.Referrers().ToListAsync()));
    }

    [Fact(DisplayName = "AC1: WhereIn takes its soft filter from the fresh root it builds, and that root's own IncludingDeleted reaches the deleted row")]
    public async Task WhereIn_filters_through_its_own_root_slot()
    {
        var withEscape = await db.Referrers()
            .WhereIn<SoftOther>(referrer => referrer.SoftOtherId, subquery => subquery.IncludingDeleted(), other => other.Id)
            .ToListAsync();

        Assert.Equal(BothReferrers, TOtherPath.Ids(withEscape));
    }
}
