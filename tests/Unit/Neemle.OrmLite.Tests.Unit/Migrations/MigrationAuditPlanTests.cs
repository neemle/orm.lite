using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// ORML-403: MigrationOps.Audit audits the nodes the runner runs, which are the nodes of Plan when Plan is set and
// otherwise the nodes of Nodes, and it invokes exactly one of the two declarations, once.
public sealed class MigrationAuditPlanTests
{
    private static readonly Node[] Invertible = [new RenameTable("a", "b")];
    private static readonly Node[] NotInvertible = [new SetComment("docs", null, "x")];

    private static MigrationContribution Hand(Reversibility reversibility, Action<MigrationBuilder>? down = null) =>
        new("0300_plan", reversibility, _ => [], down);

    private static Func<ISqlProvider, (IReadOnlyList<Node>, MigrationOptions)> CountedPlan(Node[] nodes, int[] calls) =>
        _ =>
        {
            calls[0]++;
            return (nodes, MigrationOptions.None);
        };

    private static Func<ISqlProvider, IReadOnlyList<Node>> CountedNodes(Node[] nodes, int[] calls) =>
        _ =>
        {
            calls[0]++;
            return nodes;
        };

    [Fact(DisplayName = "a contribution that sets both is audited from Plan, and only Plan is invoked, once")]
    public void Both_set_is_audited_from_plan_once()
    {
        int[] planCalls = [0], nodesCalls = [0];
        var contribution = Hand(Reversibility.Reversible) with { Nodes = CountedNodes(Invertible, nodesCalls) };
        contribution = contribution with { Plan = CountedPlan(NotInvertible, planCalls) };

        var finding = MigrationOps.Audit(contribution, PostgresProvider.Instance);

        Assert.Equal(ReversibilityFinding.DeclaredReversibleButNotInvertible, finding);
        Assert.Equal(1, planCalls[0]);
        Assert.Equal(0, nodesCalls[0]);
    }

    [Fact(DisplayName = "a Nodes-only contribution is audited from Nodes, invoked once")]
    public void Nodes_only_is_invoked_once()
    {
        int[] nodesCalls = [0];
        var contribution = Hand(Reversibility.Reversible) with { Nodes = CountedNodes(NotInvertible, nodesCalls) };

        var finding = MigrationOps.Audit(contribution, PostgresProvider.Instance);

        Assert.Equal(ReversibilityFinding.DeclaredReversibleButNotInvertible, finding);
        Assert.Equal(1, nodesCalls[0]);
    }

    [Fact(DisplayName = "a Plan-only contribution of invertible nodes declared Reversible is clean")]
    public void Plan_only_invertible_is_clean()
    {
        var contribution = Hand(Reversibility.Reversible) with { Plan = CountedPlan(Invertible, [0]) };

        Assert.Equal(ReversibilityFinding.None, MigrationOps.Audit(contribution, PostgresProvider.Instance));
    }

    [Fact(DisplayName = "a Plan-only contribution of invertible nodes declared Irreversible is reported as invertible")]
    public void Plan_only_irreversible_but_invertible()
    {
        var contribution = Hand(Reversibility.Irreversible) with { Plan = CountedPlan(Invertible, [0]) };

        Assert.Equal(
            ReversibilityFinding.DeclaredIrreversibleButInvertible,
            MigrationOps.Audit(contribution, PostgresProvider.Instance));
    }

    [Fact(DisplayName = "a Plan-only contribution of non-invertible nodes with a Down override is clean")]
    public void Plan_only_with_a_down_override_is_clean()
    {
        var contribution = Hand(Reversibility.Reversible, _ => { }) with { Plan = CountedPlan(NotInvertible, [0]) };

        Assert.Equal(ReversibilityFinding.None, MigrationOps.Audit(contribution, PostgresProvider.Instance));
    }

    [Fact(DisplayName = "a contribution with neither Nodes nor Plan has no declaration to audit and reports nothing")]
    public void Neither_declared_reports_nothing()
    {
        var contribution = Hand(Reversibility.Reversible);

        Assert.Equal(ReversibilityFinding.None, MigrationOps.Audit(contribution, PostgresProvider.Instance));
    }

    [Fact(DisplayName = "a Nodes declaration that returns no list is refused as the list form refuses it")]
    public void A_nodes_declaration_with_no_list_is_refused()
    {
        var contribution = Hand(Reversibility.Reversible) with { Nodes = _ => null! };

        Assert.Throws<ArgumentNullException>(() => MigrationOps.Audit(contribution, PostgresProvider.Instance));
    }
}
