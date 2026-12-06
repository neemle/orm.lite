// Provenance (F10, FULL, round 1): second-opinion lane test for ORML-403. MigrationOps.Audit now invokes Plan, whose
// declaration can refuse a timeout; the refusal names the migration, as the runner's own refusal does.
using Neemle.OrmLite.Postgres;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

public sealed class MigrationAuditPlanOptionsTests
{
    private static MigrationContribution PlanOf(string version, TimeSpan lockTimeout) =>
        new(version, Reversibility.Reversible, _ => [], null)
        {
            Plan = provider =>
            {
                var b = new MigrationBuilder(provider);
                b.LockTimeout(lockTimeout);
                return (b.Nodes, b.Options);
            },
        };

    [Fact(DisplayName = "Audit names the migration whose Plan declares a timeout that no engine can hold")]
    public void A_timeout_refusal_of_the_plan_names_the_migration()
    {
        var refusal = Assert.Throws<ArgumentOutOfRangeException>(
            () => MigrationOps.Audit(PlanOf("0400_timeout", TimeSpan.Zero), PostgresProvider.Instance));

        Assert.Contains("migration 0400_timeout", refusal.Message, StringComparison.Ordinal);
        Assert.Equal("LockTimeout", refusal.ParamName);
    }

    [Fact(DisplayName = "an Audit of a Plan with a valid timeout is unchanged")]
    public void A_valid_timeout_is_audited_as_before()
    {
        var finding = MigrationOps.Audit(PlanOf("0401_ok", TimeSpan.FromSeconds(5)), PostgresProvider.Instance);

        Assert.Equal(ReversibilityFinding.None, finding);
    }
}
