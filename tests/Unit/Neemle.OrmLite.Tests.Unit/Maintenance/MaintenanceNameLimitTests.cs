using Neemle.OrmLite.Postgres;

namespace Neemle.OrmLite.Tests.Unit.Maintenance;

// ORML-376 (section 803 FULL, F6-M1): ANALYZE and REINDEX write a table or an index name through the maintenance
// renderers, which compile no node, so the byte limit is checked there: PostgreSQL would cut a name over 63 bytes and
// address another object that starts with the same bytes.
public sealed class MaintenanceNameLimitTests
{
    private static readonly string At = new('t', 63);

    private static readonly string Over = new('t', 64);

    [Fact(DisplayName = "ANALYZE of a table name of 64 bytes is refused, and one of 63 is written")]
    public void Analyze_holds_the_table_to_the_limit()
    {
        var refusal = Assert.Throws<IdentifierTooLongException>(
            () => PostgresProvider.Instance.RenderAnalyze(Fixtures.Table(Over)));

        Assert.Equal(("postgres", "table", Over, 64, 63),
            (refusal.Provider, refusal.Kind, refusal.Name, refusal.Bytes, refusal.Limit));
        var kept = PostgresProvider.Instance.RenderAnalyze(Fixtures.Table(At));
        Assert.Contains(At, kept, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "REINDEX TABLE of a table name of 64 bytes is refused, and one of 63 is written")]
    public void Reindex_holds_the_table_to_the_limit()
    {
        var refusal = Assert.Throws<IdentifierTooLongException>(
            () => PostgresProvider.Instance.RenderReindex(Fixtures.Table(Over), null));

        Assert.Equal(("table", Over), (refusal.Kind, refusal.Name));
        var kept = PostgresProvider.Instance.RenderReindex(Fixtures.Table(At), null);
        Assert.Contains(At, kept, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "REINDEX INDEX of an index name of 64 bytes is refused, and one of 63 is written")]
    public void Reindex_holds_the_index_to_the_limit()
    {
        var refusal = Assert.Throws<IdentifierTooLongException>(
            () => PostgresProvider.Instance.RenderReindex(null, Fixtures.Index(Over)));

        Assert.Equal(("index", Over), (refusal.Kind, refusal.Name));
        var kept = PostgresProvider.Instance.RenderReindex(null, Fixtures.Index(At));
        Assert.Contains(At, kept, StringComparison.Ordinal);
    }
}
