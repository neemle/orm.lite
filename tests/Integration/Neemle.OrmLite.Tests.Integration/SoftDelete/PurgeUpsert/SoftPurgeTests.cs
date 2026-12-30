using Neemle.OrmLite.Tests.SoftDelete.Fixtures;
using Neemle.OrmLite.Tests.Integration.SoftDelete.Writes;
using Neemle.OrmLite;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.SoftDelete.PurgeUpsert;

public sealed class SoftPurgeTests : SoftWriteProbe
{
    private const string UnfilteredPurgeRefusal = "PurgeAsync requires a Where (refusing an unfiltered DELETE).";

    private async Task<long> PresentAsync(Guid id) =>
        (long)(await ScalarAsync("SELECT COUNT(*) FROM soft_roots WHERE id = $id", ("$id", id)))!;

    [Fact(DisplayName = "AC7: PurgeAsync removes the matching live row and the matching soft-deleted row, and leaves the rest")]
    public async Task Purge_removes_live_and_deleted_matches_only()
    {
        var before = await RowCountAsync();

        var removed = await Db.Roots().Where(r => r.Name == SoftDeleteDb.DeletedName).PurgeAsync();

        Assert.Equal(1, removed);
        Assert.Equal(0, await PresentAsync(SoftDeleteDb.DeletedRootId));
        Assert.Equal(before - 1, await RowCountAsync());
        Assert.Equal(1, await PresentAsync(SoftDeleteDb.LiveRootId));

        Assert.Equal(1, await Db.Roots().Where(r => r.Name == SoftDeleteDb.LiveName).PurgeAsync());
        Assert.Equal(0, await RowCountAsync());
    }

    [Fact(DisplayName = "AC7: PurgeAsync with no Where is refused and removes nothing")]
    public async Task Unfiltered_purge_is_refused_and_removes_nothing()
    {
        var before = await RowCountAsync();

        var thrown = await Assert.ThrowsAsync<InvalidOperationException>(() => Db.Roots().PurgeAsync());

        Assert.Equal(UnfilteredPurgeRefusal, thrown.Message);
        Assert.Equal(before, await RowCountAsync());
    }
}
