// Provenance (F10, FULL, round 1): reviewer test for ORML-403, admitted unchanged apart from this header. The
// contribution form of Audit must not answer clean for a Plan that declares no nodes.
using Neemle.OrmLite.Postgres;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// ORML-403: the contribution form of Audit must not answer "clean" for a Plan that declares no nodes; the list form
// refuses the same input and the runner cannot run it.
public sealed class MigrationAuditNullNodesTests
{
    [Fact(DisplayName = "a Plan that declares no nodes is refused, not audited as clean")]
    public void A_plan_with_no_nodes_is_not_clean()
    {
        var contribution = new MigrationContribution("0300_no_nodes", Reversibility.Reversible, _ => [], null)
        {
            Plan = _ => (null!, MigrationOptions.None),
        };

        Assert.Throws<ArgumentNullException>(() => MigrationOps.Audit(contribution, PostgresProvider.Instance));
    }
}
