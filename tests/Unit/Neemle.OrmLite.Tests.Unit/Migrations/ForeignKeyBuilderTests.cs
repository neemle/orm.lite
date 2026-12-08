using System.Collections.Immutable;
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// ORML-278 on the Unit tier: what MigrationBuilder.AddForeignKey leaves in the builder, in each of its three forms. The
// engines are the Integration tier's; the text is ForeignKeyRenderingTests'.
public sealed class ForeignKeyBuilderTests
{
    private static readonly ReferentialAction?[] Choices =
        [null, ReferentialAction.NoAction, ReferentialAction.Restrict, ReferentialAction.Cascade, ReferentialAction.SetNull];

    public static TheoryData<ReferentialAction?, ReferentialAction?> Pairs()
    {
        var pairs = new TheoryData<ReferentialAction?, ReferentialAction?>();
        foreach (var onDelete in Choices)
            foreach (var onUpdate in Choices)
                pairs.Add(onDelete, onUpdate);
        return pairs;
    }

    [Fact(DisplayName = "the five-string member leaves the node it always left, with no action on either side")]
    public void The_five_string_member_is_unchanged()
    {
        var builder = ForeignKeyNodes.Builder();

        var returned = builder.AddForeignKey("fk", "child", "a", "parent", "id");

        Assert.Same(builder, returned);
        Assert.Equal(ForeignKeyNodes.Expected(["a"], ["id"]), ForeignKeyNodes.Only(builder));
    }

    // ORML-418 (F9 ADR 7d7cc616, D1): this test pinned that the member accepted a null column and added a node whose
    // ColumnRef had a null name. It now pins the refusal at the call, by parameter, with nothing added.
    [Fact(DisplayName = "the five-string member refuses a column that is null where it is called, and adds nothing")]
    public void The_five_string_member_checks_its_column()
    {
        var builder = ForeignKeyNodes.Builder();

        var error = Assert.Throws<ArgumentNullException>(
            () => builder.AddForeignKey("fk", "child", null!, "parent", "id"));

        Assert.Equal("column", error.ParamName);
        Assert.Empty(builder.Nodes);
    }

    [Theory(DisplayName = "the single-column member with actions leaves one node holding exactly the two actions given")]
    [MemberData(nameof(Pairs))]
    public void The_single_column_member_carries_both_actions(ReferentialAction? onDelete, ReferentialAction? onUpdate)
    {
        var builder = ForeignKeyNodes.Builder();

        var returned = builder.AddForeignKeyWithActions("fk", "child", "a", "parent", "id", onDelete, onUpdate);

        Assert.Same(builder, returned);
        Assert.Equal(ForeignKeyNodes.Expected(["a"], ["id"], onDelete, onUpdate), ForeignKeyNodes.Only(builder));
    }

    [Fact(DisplayName = "one action given by name leaves the other unset")]
    public void One_action_by_name()
    {
        var deleteOnly = ForeignKeyNodes.Builder();
        var updateOnly = ForeignKeyNodes.Builder();

        deleteOnly.AddForeignKeyWithActions("fk", "child", "a", "parent", "id", onDelete: ReferentialAction.SetNull);
        updateOnly.AddForeignKeyWithActions("fk", "child", "a", "parent", "id", onUpdate: ReferentialAction.Restrict);

        Assert.Equal(ForeignKeyNodes.Expected(["a"], ["id"], ReferentialAction.SetNull), ForeignKeyNodes.Only(deleteOnly));
        Assert.Equal(ForeignKeyNodes.Expected(["a"], ["id"], null, ReferentialAction.Restrict), ForeignKeyNodes.Only(updateOnly));
    }

    [Theory(DisplayName = "the column-list member keeps the columns in the order given, one, two and three of them, with and without actions")]
    [InlineData(1, null, null)]
    [InlineData(2, null, null)]
    [InlineData(3, null, null)]
    [InlineData(1, ReferentialAction.Cascade, null)]
    [InlineData(2, null, ReferentialAction.Restrict)]
    [InlineData(3, ReferentialAction.SetNull, ReferentialAction.NoAction)]
    public void The_list_member_keeps_the_order(int count, ReferentialAction? onDelete, ReferentialAction? onUpdate)
    {
        string[] columns = ["c", "a", "b"];
        string[] referenced = ["z", "y", "x"];
        var builder = ForeignKeyNodes.Builder();

        var returned = builder.AddCompositeForeignKey(
            "fk", "child", columns.Take(count).ToList(), "parent", referenced.Take(count).ToList(), onDelete, onUpdate);

        Assert.Same(builder, returned);
        Assert.Equal(
            ForeignKeyNodes.Expected(columns.Take(count).ToArray(), referenced.Take(count).ToArray(), onDelete, onUpdate),
            ForeignKeyNodes.Only(builder));
    }

    [Fact(DisplayName = "a list of one column leaves the node the single-column member leaves")]
    public void One_column_by_either_member_is_one_node()
    {
        var single = ForeignKeyNodes.Builder();
        var listed = ForeignKeyNodes.Builder();

        single.AddForeignKeyWithActions(
            "fk", "child", "a", "parent", "id", ReferentialAction.Cascade, ReferentialAction.Restrict);
        listed.AddCompositeForeignKey("fk", "child", ["a"], "parent", ["id"], ReferentialAction.Cascade, ReferentialAction.Restrict);

        Assert.Equal(ForeignKeyNodes.Only(single), ForeignKeyNodes.Only(listed));
    }

    [Fact(DisplayName = "the list member takes an array, a list, an immutable array and named arguments, and the actions by name")]
    public void The_list_member_takes_every_list_shape()
    {
        var builder = ForeignKeyNodes.Builder();

        builder
            .AddCompositeForeignKey("fk", "child", new[] { "a", "b" }, "parent", new[] { "x", "y" })
            .AddCompositeForeignKey(
                "fk", "child", new List<string> { "a", "b" }, "parent", new List<string> { "x", "y" })
            .AddCompositeForeignKey(
                "fk", "child", ImmutableArray.Create("a", "b"), "parent", ImmutableArray.Create("x", "y"))
            .AddCompositeForeignKey(
                name: "fk", table: "child", columns: ["a", "b"], refTable: "parent", refColumns: ["x", "y"],
                onUpdate: ReferentialAction.Cascade);

        var nodes = builder.Nodes.Cast<AddForeignKey>().ToList();
        var plain = ForeignKeyNodes.Expected(["a", "b"], ["x", "y"]);
        Assert.Equal([plain, plain, plain, plain with { OnUpdate = ReferentialAction.Cascade }], nodes);
    }

    [Fact(DisplayName = "each call adds one node after the ones before it, and the members do not share state")]
    public void Calls_append_in_order()
    {
        var builder = ForeignKeyNodes.Builder();

        builder
            .AddForeignKey("one", "child", "a", "parent", "id")
            .AddCompositeForeignKey("two", "child", ["b", "c"], "parent", ["x", "y"], ReferentialAction.Cascade)
            .AddForeignKeyWithActions("three", "child", "d", "parent", "id", null, ReferentialAction.SetNull);

        Assert.Equal(["one", "two", "three"], builder.Nodes.Cast<AddForeignKey>().Select(n => n.Constraint));
    }
}
