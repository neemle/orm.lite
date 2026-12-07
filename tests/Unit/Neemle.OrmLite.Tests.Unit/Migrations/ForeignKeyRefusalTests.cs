using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// ORML-278 on the Unit tier: every refusal of the column-list member, by exception type, parameter and the words that
// name the key, and that none of them leaves an operation behind. The single-column member reaches the same rules.
public sealed class ForeignKeyRefusalTests
{
    private static readonly string[] One = ["a"];

    private static readonly string[] Two = ["a", "b"];

    public static TheoryData<string, Action<MigrationBuilder>, Type, string, string> Refusals() => new()
    {
        { "null columns", b => b.AddCompositeForeignKey("fk_x", "child", null!, "parent", One), typeof(ArgumentNullException), "columns", "columns" },
        { "null refColumns", b => b.AddCompositeForeignKey("fk_x", "child", One, "parent", null!), typeof(ArgumentNullException), "refColumns", "refColumns" },
        { "both null", b => b.AddCompositeForeignKey("fk_x", "child", (IReadOnlyList<string>)null!, "parent", (IReadOnlyList<string>)null!), typeof(ArgumentNullException), "columns", "columns" },
        { "empty columns", b => b.AddCompositeForeignKey("fk_x", "child", [], "parent", One), typeof(ArgumentException), "columns", "AddCompositeForeignKey 'fk_x' needs at least one column" },
        { "empty both", b => b.AddCompositeForeignKey("fk_x", "child", [], "parent", []), typeof(ArgumentException), "columns", "AddCompositeForeignKey 'fk_x' needs at least one column" },
        { "empty columns and null refColumns", b => b.AddCompositeForeignKey("fk_x", "child", [], "parent", null!), typeof(ArgumentNullException), "refColumns", "refColumns" },
        { "two against one", b => b.AddCompositeForeignKey("fk_x", "child", Two, "parent", One), typeof(ArgumentException), "refColumns", "AddCompositeForeignKey 'fk_x' has 2 column(s) and 1 referenced column(s)" },
        { "one against two", b => b.AddCompositeForeignKey("fk_x", "child", One, "parent", Two), typeof(ArgumentException), "refColumns", "AddCompositeForeignKey 'fk_x' has 1 column(s) and 2 referenced column(s)" },
        { "one against none", b => b.AddCompositeForeignKey("fk_x", "child", One, "parent", []), typeof(ArgumentException), "refColumns", "AddCompositeForeignKey 'fk_x' has 1 column(s) and 0 referenced column(s)" },
        { "undefined onDelete", b => b.AddCompositeForeignKey("fk_x", "child", One, "parent", One, (ReferentialAction)99), typeof(ArgumentOutOfRangeException), "onDelete", "AddCompositeForeignKey 'fk_x': 99 is not a defined ReferentialAction" },
        { "undefined onUpdate", b => b.AddCompositeForeignKey("fk_x", "child", One, "parent", One, null, (ReferentialAction)(-1)), typeof(ArgumentOutOfRangeException), "onUpdate", "AddCompositeForeignKey 'fk_x': -1 is not a defined ReferentialAction" },
        { "undefined onDelete beside a good onUpdate", b => b.AddCompositeForeignKey("fk_x", "child", One, "parent", One, (ReferentialAction)4, ReferentialAction.Cascade), typeof(ArgumentOutOfRangeException), "onDelete", "AddCompositeForeignKey 'fk_x': 4 is not a defined ReferentialAction" },
        { "both undefined name onDelete first", b => b.AddCompositeForeignKey("fk_x", "child", One, "parent", One, (ReferentialAction)7, (ReferentialAction)8), typeof(ArgumentOutOfRangeException), "onDelete", "AddCompositeForeignKey 'fk_x': 7 is not a defined ReferentialAction" },
        { "a mismatch beats an undefined action", b => b.AddCompositeForeignKey("fk_x", "child", Two, "parent", One, (ReferentialAction)9), typeof(ArgumentException), "refColumns", "AddCompositeForeignKey 'fk_x' has 2 column(s) and 1 referenced column(s)" },
        { "single-column member, undefined onDelete", b => b.AddForeignKeyWithActions("fk_x", "child", "a", "parent", "id", (ReferentialAction)99), typeof(ArgumentOutOfRangeException), "onDelete", "AddForeignKeyWithActions 'fk_x': 99 is not a defined ReferentialAction" },
        { "single-column member, undefined onUpdate", b => b.AddForeignKeyWithActions("fk_x", "child", "a", "parent", "id", null, (ReferentialAction)99), typeof(ArgumentOutOfRangeException), "onUpdate", "AddForeignKeyWithActions 'fk_x': 99 is not a defined ReferentialAction" },
    };

    [Theory(DisplayName = "each refusal names its parameter and the key, is the type that parameter calls for, and leaves the builder without an operation")]
    [MemberData(nameof(Refusals))]
    public void Each_refusal(string why, Action<MigrationBuilder> call, Type type, string parameter, string words)
    {
        var builder = ForeignKeyNodes.Builder();

        var refusal = Assert.ThrowsAny<ArgumentException>(() => call(builder));

        Assert.True(refusal.GetType() == type, why + ": " + refusal.GetType());
        Assert.Equal(parameter, refusal.ParamName);
        Assert.Contains(words, refusal.Message, StringComparison.Ordinal);
        Assert.Empty(builder.Nodes);
    }

    [Fact(DisplayName = "the refusal of an undefined action carries the value it was given")]
    public void The_undefined_action_is_the_actual_value()
    {
        var builder = ForeignKeyNodes.Builder();

        var onDelete = Assert.Throws<ArgumentOutOfRangeException>(
            () => builder.AddCompositeForeignKey("fk", "child", One, "parent", One, (ReferentialAction)42));
        var onUpdate = Assert.Throws<ArgumentOutOfRangeException>(
            () => builder.AddCompositeForeignKey("fk", "child", One, "parent", One, null, (ReferentialAction)43));

        Assert.Equal((ReferentialAction)42, onDelete.ActualValue);
        Assert.Equal((ReferentialAction)43, onUpdate.ActualValue);
    }

    [Fact(DisplayName = "a refusal leaves an earlier operation alone, and a valid call after it adds its node")]
    public void A_later_valid_call_still_adds_its_node()
    {
        var builder = ForeignKeyNodes.Builder();
        builder.AddForeignKey("before", "child", "a", "parent", "id");

        Assert.Throws<ArgumentException>(() => builder.AddCompositeForeignKey("fk", "child", Two, "parent", One));
        builder.AddCompositeForeignKey("after", "child", Two, "parent", Two, ReferentialAction.Cascade);

        Assert.Equal(["before", "after"], builder.Nodes.Cast<AddForeignKey>().Select(n => n.Constraint));
    }

    [Fact(DisplayName = "every defined action is accepted in either position, and a missing one is not refused")]
    public void Every_defined_action_passes()
    {
        var builder = ForeignKeyNodes.Builder();

        foreach (var action in Enum.GetValues<ReferentialAction>())
            builder.AddCompositeForeignKey("fk", "child", One, "parent", One, action, action);
        builder.AddCompositeForeignKey("fk", "child", One, "parent", One, null, null);

        Assert.Equal(5, builder.Nodes.Count);
    }
}
