// Provenance (ORML-367, section 803 FULL, round 2): reviewer-authored, placed unchanged except this header, the
// namespace using order and line wrapping.
using Neemle.OrmLite.Postgres;

namespace Neemle.OrmLite.Tests.Unit.Maintenance;

// ORML-376 (round 2, F6-R2-1): REFRESH MATERIALIZED VIEW writes the view name quoted through SqlWriter.Ident, so the
// 63-byte rule of the maintenance renderers must hold here too: PostgreSQL cuts the name and refreshes the view that
// starts with the same bytes.
public sealed class MaterializedRefreshNameLimitTests
{
    private static readonly string At = new('v', 63);

    private static readonly string Over = new('v', 64);

    [Fact(DisplayName = "REFRESH MATERIALIZED VIEW of a view name of 64 bytes is refused, and one of 63 is written")]
    public void Refresh_holds_the_view_to_the_limit()
    {
        var refusal = Assert.Throws<IdentifierTooLongException>(
            () => PostgresProvider.Instance.RefreshMaterializedView(Over));

        Assert.Equal(("postgres", "view", Over, 64, 63),
            (refusal.Provider, refusal.Kind, refusal.Name, refusal.Bytes, refusal.Limit));
        Assert.Contains(At, PostgresProvider.Instance.RefreshMaterializedView(At).Text, StringComparison.Ordinal);
    }
}
