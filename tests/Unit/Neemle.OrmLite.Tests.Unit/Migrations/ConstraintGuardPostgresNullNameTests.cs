using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

public sealed class ConstraintGuardPostgresNullNameTests
{
    private static UniqueDef Unique => new("k", [new ColumnRef("a")]);

    private static readonly Dictionary<string, Func<Node>> Shapes = new()
    {
        ["a null table of the drop"] = () => new Script([new AddConstraint("child", Unique), new DropForeignKey("k", null!)]),
        ["a null table of the earlier add"] = () => new Script([new AddConstraint(null!, Unique), new DropForeignKey("k", "child")]),
        ["no statement list"] = () => new Script(null!),
    };

    public static TheoryData<string> Labels => [.. Shapes.Keys];

    [Theory(DisplayName = "ORML-407 a Script that holds a null table name or no statement list is still refused as a null "
        + "argument with the drop guard run first")]
    [MemberData(nameof(Labels))]
    public void A_null_is_an_argument_refusal(string label)
    {
        var script = Shapes[label]();

        Assert.Throws<ArgumentNullException>(() => PostgresProvider.Instance.Planner!.Validate([script]));
    }
}
