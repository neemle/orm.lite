using Neemle.OrmLite.Tests.SoftDelete.Fixtures;
using Neemle.OrmLite;
using Xunit;

namespace Neemle.OrmLite.Tests.Integration.SoftDelete.EscapeScope;

public sealed class RootEscapeDoesNotReachTOtherTests(SoftDeleteDb db) : IClassFixture<SoftDeleteDb>
{
    private static readonly Guid[] BothRoots = new[] { SoftDeleteDb.LiveRootId, SoftDeleteDb.DeletedRootId }.Order().ToArray();

    private static readonly Guid[] OnlyLiveRoot = [SoftDeleteDb.LiveRootId];

    private static Guid[] Ids(IEnumerable<SoftRoot> roots) => roots.Select(r => r.Id).Order().ToArray();

    [Fact(DisplayName = "AC2(b) control: a root IncludingDeleted() returns the soft-deleted root, so the escape under test is active")]
    public async Task The_root_escape_reaches_the_deleted_root()
    {
        Assert.Equal(BothRoots, Ids(await db.Roots().IncludingDeleted().ToListAsync()));
    }

    [Fact(DisplayName = "AC2(b): Root.IncludingDeleted().WhereExists<SoftOther> still excludes the soft-deleted TOther row")]
    public async Task WhereExists_after_the_root_escape_excludes_the_deleted_other()
    {
        var roots = await db.Roots().IncludingDeleted()
            .WhereExists<SoftOther>((root, other) => other.Name == root.Name)
            .ToListAsync();

        Assert.Equal(OnlyLiveRoot, Ids(roots));
    }

    [Fact(DisplayName = "AC2(b): a Root.IncludingDeleted() predicate using Db.Exists<SoftOther> still excludes the soft-deleted TOther row")]
    public async Task Db_Exists_after_the_root_escape_excludes_the_deleted_other()
    {
        var roots = await db.Roots().IncludingDeleted()
            .Where(root => Db.Exists<SoftOther>(other => other.Name == root.Name))
            .ToListAsync();

        Assert.Equal(OnlyLiveRoot, Ids(roots));
    }
}
