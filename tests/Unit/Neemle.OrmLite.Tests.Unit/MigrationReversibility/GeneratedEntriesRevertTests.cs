using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.MigrationReversibility;

public sealed class GeneratedEntriesRevertTests
{
    private static EntityDescriptor Doc(bool soft)
    {
        var doc = EntityDescriptor.Of("global::T.Doc", "docs", true)
            .Property("Id", "id", ColumnType.Uuid, false, true)
            .Property("Name", "name", ColumnType.Text, false, false)
            .Property("DeletedAt", "deleted_at", ColumnType.Timestamp, true, false)
            .Index("ix_docs_name", true, false, "name");
        return soft ? doc.SoftDelete("DeletedAt", "deleted_at", "doc") : doc;
    }

    private const string BaselinePrefix = "0000_baseline_";

    private static ReversibilityFinding AuditOf(MigrationContribution c) => MigrationOps.Audit(
        c.Nodes!(PostgresProvider.Instance), c.Reversibility, hasDownOverride: c.Down is not null);

    [Theory(DisplayName = "every generated entry that carries operations declares what its operations can derive, "
        + "except the baseline, which is declared Irreversible on purpose although its derived Down is invertible")]
    [InlineData(false, 3)]
    [InlineData(true, 3)]
    public void Every_generated_entry_is_audited_clean(bool soft, int expectedEntries)
    {
        var entries = OrmSchema.Of("Tok", Doc(soft)).Contributions().Where(c => c.Nodes is not null).ToList();

        var baseline = Assert.Single(entries, c => c.Version.StartsWith(BaselinePrefix, StringComparison.Ordinal));
        Assert.Equal(expectedEntries, entries.Count);
        Assert.Equal(ReversibilityFinding.DeclaredIrreversibleButInvertible, AuditOf(baseline));
        var others = entries.Where(c => c.Version != baseline.Version);
        Assert.All(others, c => Assert.Equal(ReversibilityFinding.None, AuditOf(c)));
    }
}
