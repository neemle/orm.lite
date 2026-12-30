using Neemle.OrmLite.Tests.SoftDelete.Fixtures;
using Neemle.OrmLite.Tests.Unit.SoftDelete.Fixtures;
using Neemle.OrmLite;
using Xunit;
using Neemle.OrmLite.Postgres;

namespace Neemle.OrmLite.Tests.Unit.SoftDelete.Writes;

public sealed class SoftDeleteQueryWriteRenderingTests
{
    private const string UnfilteredDeleteRefusal = "DeleteAsync requires a Where (refusing an unfiltered DELETE).";

    private const string UnfilteredDeleteReturningRefusal = "DeleteReturningAsync requires a Where (refusing an unfiltered DELETE).";

    private const string UnfilteredUpdateReturningRefusal = "UpdateReturningAsync requires a Where (refusing an unfiltered UPDATE).";

    [Fact(DisplayName = "AC3: Query.DeleteAsync renders one UPDATE that sets the soft column from the database clock over live rows, and no DELETE")]
    public void Query_delete_renders_an_update_over_live_rows()
    {
        var sql = SoftRootRender.Roots().Where(r => r.Rank == 10).RenderDelete();

        Assert.Equal("UPDATE \"soft_roots\" SET \"deleted_at\" = now() WHERE \"deleted_at\" IS NULL AND \"rank\" = @p0", sql);
    }

    [Fact(DisplayName = "AC3: Query.DeleteReturningAsync renders the same UPDATE over live rows with a RETURNING clause, and no DELETE")]
    public void Query_delete_returning_renders_an_update_over_live_rows()
    {
        var sql = SoftRootRender.Roots().Where(r => r.Rank == 10).RenderDeleteReturning([r => r.Id]);

        Assert.Equal("UPDATE \"soft_roots\" SET \"deleted_at\" = now() WHERE \"deleted_at\" IS NULL AND \"rank\" = @p0 RETURNING \"id\"", sql);
    }

    [Fact(DisplayName = "AC3 control: a non-soft entity's Query.DeleteAsync still renders a physical DELETE")]
    public void A_non_soft_entity_still_renders_a_physical_delete()
    {
        var sql = new Query<SoftReferrer>(
            TestContext.Of(new NeverUsedDataSource(), PostgresProvider.Instance),
            SoftReferrer.Map)
            .Where(r => r.Name == "x").RenderDelete();

        Assert.Equal("DELETE FROM \"soft_referrers\" WHERE \"name\" = @p0", sql);
    }

    [Fact(DisplayName = "AC4: Query.UpdateReturningAsync renders the live predicate without the escape and not after it")]
    public void Query_update_returning_renders_the_live_predicate_only_without_the_escape()
    {
        var live = SoftRootRender.Roots().Where(r => r.Rank == 10).Set(r => r.Name, "n").RenderUpdateReturning([r => r.Id]);
        var escaped = SoftRootRender.Roots().IncludingDeleted().Where(r => r.Rank == 10).Set(r => r.Name, "n").RenderUpdateReturning([r => r.Id]);

        Assert.Contains("\"deleted_at\" IS NULL", live);
        Assert.DoesNotContain("\"deleted_at\" IS NULL", escaped);
    }

    [Fact(DisplayName = "AC5: both RETURNING forms with no user Where are refused with the existing messages on a soft-delete entity")]
    public void Unfiltered_returning_forms_are_refused()
    {
        var delete = Assert.Throws<InvalidOperationException>(() => SoftRootRender.Roots().RenderDeleteReturning([r => r.Id]));
        var update = Assert.Throws<InvalidOperationException>(() => SoftRootRender.Roots().Set(r => r.Rank, 7).RenderUpdateReturning([r => r.Id]));

        Assert.Equal(UnfilteredDeleteReturningRefusal, delete.Message);
        Assert.Equal(UnfilteredUpdateReturningRefusal, update.Message);
    }

    [Fact(DisplayName = "AC5: the unfiltered refusal is the same after IncludingDeleted()")]
    public void Unfiltered_delete_is_refused_after_the_escape()
    {
        var thrown = Assert.Throws<InvalidOperationException>(() => SoftRootRender.Roots().IncludingDeleted().RenderDelete());

        Assert.Equal(UnfilteredDeleteRefusal, thrown.Message);
    }
}
