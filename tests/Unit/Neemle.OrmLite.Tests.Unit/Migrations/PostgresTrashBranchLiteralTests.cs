// Provenance (ORML-363, FULL, round 1): reviewer-authored, placed unchanged except this header.
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// ORML-363 F15 FULL (QA803) round 1: the entity and table text of a hand-built SoftTrashBranch is a string literal that
// holds caller text (the node is public; only CatalogStatements validates the names), so on PostgreSQL it follows the
// one rule.
public sealed class PostgresTrashBranchLiteralTests
{
    private static string Render(Node node) => PostgresProvider.Instance.CreateSerializer().Fragment(node);

    private static SoftTrashBranch Branch(string entity, string table) =>
        new(entity, table, "id", null, "deleted_at", null,
            new Where(NodeList.Of([new IsNotNull(new ColumnRef("deleted_at"))])));

    [Fact(DisplayName = "a backslash in the entity or table text of a SoftTrashBranch is an escape string, doubled")]
    public void A_backslash_in_a_trash_branch_literal_is_an_escape_string()
    {
        var text = Render(Branch("e\\x", "t\\y"));

        Assert.Contains("SELECT E'e\\\\x' AS entity, E't\\\\y' AS source_table", text, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a plain entity and table text of a SoftTrashBranch stays the plain literal")]
    public void A_plain_trash_branch_literal_is_unchanged()
    {
        var text = Render(Branch("ent", "tbl"));

        Assert.Contains("SELECT 'ent' AS entity, 'tbl' AS source_table", text, StringComparison.Ordinal);
    }
}
