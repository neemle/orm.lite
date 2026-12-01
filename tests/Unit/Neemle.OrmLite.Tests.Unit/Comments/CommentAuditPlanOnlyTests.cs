using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;

namespace Neemle.OrmLite.Tests.Unit.Comments;

// Reviewer attack (ORML-283, FULL, round 2): MigrationOps.Audit reads only MigrationContribution.Nodes, but the runner
// derives a Down from Plan when Plan is the only declaration. A Reversible migration whose comment op has no prior is
// then refused at revert time while the audit reports nothing.
public sealed class CommentAuditPlanOnlyTests
{
    private const string Held = "HELD (§803.8): ORML-403 owes MigrationOps.Audit reads the Plan of a contribution";

    private static MigrationContribution NodesOnly(string version, params Node[] nodes) =>
        new(version, Reversibility.Reversible, _ => [], null)
        {
            Nodes = _ => nodes,
        };

    private static MigrationContribution PlanOnly(string version, params Node[] nodes) =>
        new(version, Reversibility.Reversible, _ => [], null)
        {
            Plan = _ => (nodes, MigrationOptions.None),
        };

    [Fact(DisplayName = "a Nodes-only migration declared Reversible, whose comment op has no prior, is audited as not invertible")]
    public void Audit_sees_a_nodes_only_contribution()
    {
        var finding = MigrationOps.Audit(NodesOnly("0100_nodes", new SetComment("docs", null, "x")), PostgresProvider.Instance);

        Assert.Equal(ReversibilityFinding.DeclaredReversibleButNotInvertible, finding);
    }

    [Fact(DisplayName = "a Plan-only migration declared Reversible, whose comment op has no prior, is audited as not invertible, as a Nodes-only one is", Skip = Held)]
    public void Audit_sees_a_plan_only_contribution()
    {
        var finding = MigrationOps.Audit(PlanOnly("0200_plan", new SetComment("docs", null, "x")), PostgresProvider.Instance);

        Assert.Equal(ReversibilityFinding.DeclaredReversibleButNotInvertible, finding);
    }
}
