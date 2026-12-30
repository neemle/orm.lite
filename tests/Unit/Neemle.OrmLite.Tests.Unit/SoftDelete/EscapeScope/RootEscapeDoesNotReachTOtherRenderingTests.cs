using Neemle.OrmLite.Tests.SoftDelete.Fixtures;
using Neemle.OrmLite.Tests.Unit.SoftDelete.Fixtures;
using Neemle.OrmLite;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.SoftDelete.EscapeScope;

public sealed class RootEscapeDoesNotReachTOtherRenderingTests
{
    private const string OtherLiveTerm = "s0.\"deleted_at\" IS NULL) ASC NULLS LAST";

    private const string RootLiveTerm = "\"soft_roots\".\"deleted_at\" IS NULL";

    [Theory(DisplayName = "AC2(b): Root.IncludingDeleted() ordered by a JSON key of a soft TOther renders the TOther live predicate and no root live predicate")]
    [InlineData(false)]
    [InlineData(true)]
    public void A_JSON_order_after_the_root_escape_keeps_the_TOther_live_predicate(bool then)
    {
        var escaped = SoftRootRender.Roots().IncludingDeleted();
        var sql = then
            ? escaped.ThenByJsonKeyOf<SoftOther>(
                (root, other) => other.Id == root.Id, other => other.Name, new JsonKeyOrdering(new JsonKey("tier"), false, false, JsonValueOrder.Text, [])).RenderSelect()
            : escaped.OrderByJsonKeyOf<SoftOther>(
                (root, other) => other.Id == root.Id, other => other.Name, new JsonKeyOrdering(new JsonKey("tier"), false, false, JsonValueOrder.Text, [])).RenderSelect();

        Assert.Contains(OtherLiveTerm, sql, StringComparison.Ordinal);
        Assert.DoesNotContain(RootLiveTerm, sql, StringComparison.Ordinal);
    }
}
