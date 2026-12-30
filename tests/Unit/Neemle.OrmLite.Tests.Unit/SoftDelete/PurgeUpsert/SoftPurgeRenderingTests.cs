using Neemle.OrmLite.Tests.SoftDelete.Fixtures;
using Neemle.OrmLite.Tests.Unit.SoftDelete.Fixtures;
using Neemle.OrmLite;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.SoftDelete.PurgeUpsert;

public sealed class SoftPurgeRenderingTests
{
    private const string UnfilteredPurgeRefusal = "PurgeAsync requires a Where (refusing an unfiltered DELETE).";

    [Fact(DisplayName = "AC7: Query.RenderPurge of a soft entity is a physical DELETE with no live predicate, so it reaches deleted rows")]
    public void Purge_renders_a_physical_delete_over_every_row()
    {
        var sql = SoftRootRender.Roots().Where(r => r.Rank == 10).RenderPurge();

        Assert.Equal("DELETE FROM \"soft_roots\" WHERE \"rank\" = @p0", sql);
    }

    [Fact(DisplayName = "AC7: Query.RenderPurge with no Where is refused")]
    public void Purge_with_no_where_is_refused_at_render()
    {
        var thrown = Assert.Throws<InvalidOperationException>(() => SoftRootRender.Roots().RenderPurge());

        Assert.Equal(UnfilteredPurgeRefusal, thrown.Message);
    }

    [Fact(DisplayName = "AC7: no delete renderer of a soft entity other than RenderPurge starts with DELETE")]
    public void Only_purge_renders_a_physical_delete_for_a_soft_entity()
    {
        var statements = new Dictionary<string, string>
        {
            [nameof(Query<SoftRoot>.RenderDelete)] = SoftRootRender.Roots().Where(r => r.Rank == 10).RenderDelete(),
            [nameof(Query<SoftRoot>.RenderDeleteReturning)] = SoftRootRender.Roots().Where(r => r.Rank == 10).RenderDeleteReturning([r => r.Id]),
            [nameof(Query<SoftRoot>.RenderDelete) + "+escape"] = SoftRootRender.Roots().IncludingDeleted().Where(r => r.Rank == 10).RenderDelete(),
            [nameof(Query<SoftRoot>.RenderPurge)] = SoftRootRender.Roots().Where(r => r.Rank == 10).RenderPurge(),
        };

        Assert.Equal(
            [nameof(Query<SoftRoot>.RenderPurge)],
            statements.Where(s => s.Value.StartsWith("DELETE", StringComparison.Ordinal)).Select(s => s.Key).ToArray());
    }
}
