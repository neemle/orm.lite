// Provenance (F10, QA delta, ORML-403): a mutant that moved the check of the contribution after the declaration
// survived the suite. A contribution that is not a migration is refused before any declaration of it runs.
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

public sealed class MigrationAuditRequireFirstTests
{
    private static readonly Node[] Invertible = [new RenameTable("a", "b")];

    private static MigrationContribution NoVersion() => new(" ", Reversibility.Reversible, _ => [], null);

    [Fact(DisplayName = "Audit refuses a contribution without a version before it invokes its Plan")]
    public void Plan_is_not_invoked_for_a_contribution_that_is_not_a_migration()
    {
        var calls = 0;
        var contribution = NoVersion() with
        {
            Plan = _ =>
            {
                calls++;
                return (Invertible, MigrationOptions.None);
            },
        };

        Assert.Throws<InvalidOperationException>(() => MigrationOps.Audit(contribution, PostgresProvider.Instance));
        Assert.Equal(0, calls);
    }

    [Fact(DisplayName = "Audit refuses a contribution without a version before it invokes its Nodes")]
    public void Nodes_are_not_invoked_for_a_contribution_that_is_not_a_migration()
    {
        var calls = 0;
        var contribution = NoVersion() with
        {
            Nodes = _ =>
            {
                calls++;
                return Invertible;
            },
        };

        Assert.Throws<InvalidOperationException>(() => MigrationOps.Audit(contribution, PostgresProvider.Instance));
        Assert.Equal(0, calls);
    }
}
