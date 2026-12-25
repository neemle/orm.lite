using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

public sealed class ConstraintGuardPostgresTruncatedTableTests
{
    [Fact]
    public void Add_constraint_using_truncated_table_name_must_not_bypass_drop_guard()
    {
        var table = new string('a', 63);
        var column = new ColumnRef("code");
        var script = new Script([
            new AddConstraint(
                table + "_old_suffix",
                new UniqueDef("uq_code", [column])),
            new DropForeignKey("uq_code", table)
        ]);

        var refusal = Record.Exception(
            () => PostgresProvider.Instance.Planner!.Validate([script]));

        Assert.NotNull(refusal);
        Assert.Contains("uq_code", refusal.Message, StringComparison.Ordinal);
    }
}
