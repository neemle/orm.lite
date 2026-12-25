using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Xunit;

namespace Neemle.OrmLite.Tests.Unit.IdentifierNames;

public sealed class ScriptDropLengthPrecedenceAttackTests
{
    [Fact]
    public void Overlong_drop_name_is_reported_before_the_script_drop_guard()
    {
        var script = new Script([
            new AddConstraint(
                "child",
                new UniqueDef("existing_key", [new ColumnRef("code")])),
            new DropForeignKey(new string('k', 64), "child")
        ]);

        Assert.Throws<IdentifierTooLongException>(
            () => PostgresProvider.Instance.Planner!.Validate([script]));
    }
}
