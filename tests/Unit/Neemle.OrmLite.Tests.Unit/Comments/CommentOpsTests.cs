using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;

namespace Neemle.OrmLite.Tests.Unit.Comments;

// ORML-283: a comment op is Unknown unless the prior text is supplied; with it, it is Reversible and its inverse
// restores the prior state.
public sealed class CommentOpsTests
{
    private static MigrationBuilder Builder() => new(PostgresProvider.Instance);

    [Fact(DisplayName = "a comment op without a prior is Unknown and has no inverse")]
    public void Without_a_prior()
    {
        var node = new SetComment("docs", null, "x");

        Assert.Equal(OpClass.Unknown, MigrationOps.ClassOf(node));
        Assert.Null(MigrationOps.Inverse(node));
        Assert.Equal(OpClass.Unknown, MigrationOps.ClassOf(node with { Text = null }));
        Assert.Null(MigrationOps.Inverse(new SetComment("docs", "c", null)));
    }

    [Fact(DisplayName = "a comment op with a prior is Reversible, whether the prior is Absent or a text")]
    public void With_a_prior()
    {
        Assert.Equal(OpClass.Reversible, MigrationOps.ClassOf(new SetComment("docs", null, "x") { Prior = PriorComment.Absent }));
        Assert.Equal(OpClass.Reversible, MigrationOps.ClassOf(new SetComment("docs", "c", null) { Prior = PriorComment.Was("old") }));
    }

    [Fact(DisplayName = "the inverse swaps the text and the prior: a replacement restores the old text, a first comment restores none, a removal restores what it removed")]
    public void The_inverse_swaps()
    {
        Assert.Equal(
            new SetComment("docs", null, "old") { Prior = new PriorComment("new") },
            MigrationOps.Inverse(new SetComment("docs", null, "new") { Prior = PriorComment.Was("old") }));
        Assert.Equal(
            new SetComment("docs", "c", null) { Prior = new PriorComment("first") },
            MigrationOps.Inverse(new SetComment("docs", "c", "first") { Prior = PriorComment.Absent }));
        Assert.Equal(
            new SetComment("docs", "c", "gone") { Prior = PriorComment.Absent },
            MigrationOps.Inverse(new SetComment("docs", "c", null) { Prior = PriorComment.Was("gone") }));
    }

    [Fact(DisplayName = "the inverse of the inverse is the original, for a table op and a column op, a replacement, a first comment and a removal")]
    public void The_inverse_is_an_involution()
    {
        foreach (var column in new string?[] { null, "c" })
            foreach (var (text, prior) in new (string?, PriorComment)[]
                     { ("new", PriorComment.Was("old")), ("new", PriorComment.Absent), (null, PriorComment.Was("old")) })
            {
                var node = new SetComment("docs", column, text) { Prior = prior };

                var inverse = MigrationOps.Inverse(node)!;

                Assert.NotEqual(node, inverse);
                Assert.Equal(node, MigrationOps.Inverse(inverse));
            }
    }

    [Fact(DisplayName = "a body holding a comment op without its prior has no derived Down and is reported when declared Reversible")]
    public void An_unsupplied_prior_blocks_the_derived_down()
    {
        var up = Builder().SetTableComment("docs", "x").Nodes;

        Assert.Null(MigrationOps.DeriveDown(up));
        Assert.Equal(
            ReversibilityFinding.DeclaredReversibleButNotInvertible,
            MigrationOps.Audit(up, Reversibility.Reversible, hasDownOverride: false));
        Assert.Equal(ReversibilityFinding.None, MigrationOps.Audit(up, Reversibility.Reversible, hasDownOverride: true));
        Assert.Equal(ReversibilityFinding.None, MigrationOps.Audit(up, Reversibility.Irreversible, hasDownOverride: false));
    }

    [Fact(DisplayName = "a supplied prior makes the body invertible: the comment is undone first, then the table is dropped, and Audit finds nothing")]
    public void A_supplied_prior_derives_the_down_in_reverse_order()
    {
        var up = Builder()
            .CreateTable("docs", t => t.Column("id", ColumnType.Int64).Column("title", ColumnType.Text))
            .SetTableComment("docs", "the documents", PriorComment.Absent)
            .SetColumnComment("docs", "title", "the title", PriorComment.Absent)
            .Nodes;

        var down = MigrationOps.DeriveDown(up)!;

        Assert.Equal(
            [
                new SetComment("docs", "title", null) { Prior = new PriorComment("the title") },
                new SetComment("docs", null, null) { Prior = new PriorComment("the documents") },
                new DropTable("docs"),
            ],
            down);
        Assert.Equal(ReversibilityFinding.None, MigrationOps.Audit(up, Reversibility.Reversible, hasDownOverride: false));
        Assert.Equal(
            ReversibilityFinding.DeclaredIrreversibleButInvertible,
            MigrationOps.Audit(up, Reversibility.Irreversible, hasDownOverride: false));
    }

    [Fact(DisplayName = "the derived Down of a replacement renders the old text back, and of a first comment removes it")]
    public void The_derived_down_renders_the_restoring_statements()
    {
        var up = Builder()
            .SetTableComment("docs", "new", PriorComment.Was("old"))
            .SetColumnComment("docs", "title", "first", PriorComment.Absent)
            .Nodes;

        var down = DdlCompiler.Render(MigrationOps.DeriveDown(up)!, PostgresProvider.Instance);

        Assert.Equal(["COMMENT ON COLUMN \"docs\".\"title\" IS NULL", "COMMENT ON TABLE \"docs\" IS 'old'"], down);
    }
}
