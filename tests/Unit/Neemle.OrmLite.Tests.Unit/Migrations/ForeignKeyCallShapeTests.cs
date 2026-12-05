using System.Collections.Immutable;
using System.Reflection;
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// ORML-278 on the Unit tier: which AddForeignKey member each shape of call binds to, compiled by this assembly itself
// (a change of the compiler that makes one ambiguous fails this project's build, not a consumer's), and the three public
// signatures, so the one a published package carries cannot change unnoticed.
public sealed class ForeignKeyCallShapeTests
{
    private static MethodInfo[] Members() =>
        typeof(MigrationBuilder).GetMethods().Where(m => m.Name == nameof(MigrationBuilder.AddForeignKey)).ToArray();

    private static MethodInfo Member(params Type[] parameters) =>
        Assert.Single(Members(), m => m.GetParameters().Select(p => p.ParameterType).SequenceEqual(parameters));

    [Fact(DisplayName = "the builder has exactly three AddForeignKey members")]
    public void Three_members() => Assert.Equal(3, Members().Length);

    [Fact(DisplayName = "the member of the published package keeps exactly its five string parameters and its names")]
    public void The_published_signature_is_pinned()
    {
        var member = Member(typeof(string), typeof(string), typeof(string), typeof(string), typeof(string));

        Assert.Equal(typeof(MigrationBuilder), member.ReturnType);
        Assert.Equal(
            ["name", "table", "column", "refTable", "refColumn"], member.GetParameters().Select(p => p.Name));
        Assert.All(member.GetParameters(), p => Assert.False(p.IsOptional));
    }

    [Fact(DisplayName = "the single-column member with actions has the five strings, two optional nullable actions and the optional ifNotExists, in that order")]
    public void The_single_column_signature()
    {
        var member = Member(
            typeof(string), typeof(string), typeof(string), typeof(string), typeof(string),
            typeof(ReferentialAction?), typeof(ReferentialAction?), typeof(bool));

        Assert.Equal(typeof(MigrationBuilder), member.ReturnType);
        Assert.Equal(
            ["name", "table", "column", "refTable", "refColumn", "onDelete", "onUpdate", "ifNotExists"], member.GetParameters().Select(p => p.Name));
        Assert.All(member.GetParameters().Skip(5).Take(2), p => Assert.Null(p.DefaultValue));
        Assert.All(member.GetParameters().Skip(5), p => Assert.True(p.IsOptional));
        Assert.Equal(false, member.GetParameters()[7].DefaultValue);
    }

    [Fact(DisplayName = "the column-list member has two read-only lists, the same two optional nullable actions and the optional ifNotExists, in that order")]
    public void The_list_signature()
    {
        var member = Member(
            typeof(string), typeof(string), typeof(IReadOnlyList<string>), typeof(string), typeof(IReadOnlyList<string>),
            typeof(ReferentialAction?), typeof(ReferentialAction?), typeof(bool));

        Assert.Equal(typeof(MigrationBuilder), member.ReturnType);
        Assert.Equal(
            ["name", "table", "columns", "refTable", "refColumns", "onDelete", "onUpdate", "ifNotExists"], member.GetParameters().Select(p => p.Name));
        Assert.All(member.GetParameters().Skip(5), p => Assert.True(p.IsOptional));
    }

    [Fact(DisplayName = "no AddForeignKey member carries an overload priority")]
    public void No_member_has_a_priority() =>
        Assert.All(Members(), m => Assert.DoesNotContain(
            m.GetCustomAttributes(inherit: false), a => a.GetType().Name == "OverloadResolutionPriorityAttribute"));

    // The shapes that must compile and run.
    private static MigrationBuilder Shapes(MigrationBuilder b) => b
        .AddForeignKey("fk", "t", "a", "o", "id")
        .AddForeignKey("fk", "t", "a", "o", "id", ReferentialAction.Cascade)
        .AddForeignKey("fk", "t", "a", "o", "id", ReferentialAction.Cascade, ReferentialAction.SetNull)
        .AddForeignKey("fk", "t", "a", "o", "id", onUpdate: ReferentialAction.Cascade)
        .AddForeignKey("fk", "t", "a", "o", "id", null)
        .AddForeignKey("fk", "t", ["a"], "o", ["id"])
        .AddForeignKey("fk", "t", ["a"], "o", ["id"], null, ReferentialAction.Cascade)
        .AddForeignKey("fk", "t", new[] { "a" }, "o", new[] { "id" })
        .AddForeignKey("fk", "t", new List<string> { "a" }, "o", new List<string> { "id" })
        .AddForeignKey("fk", "t", ImmutableArray.Create("a"), "o", ImmutableArray.Create("id"));

    // The shapes that must compile and are never invoked (ORML-418): an untyped null in the column and the
    // referenced-column position fits a string and a list alike and binds to the five-string member, which refuses it
    // when called. The refusal is pinned in Untyped_nulls_bind_to_the_published_member; here only the binding is.
    private static MigrationBuilder NullShapes(MigrationBuilder b) => b
        .AddForeignKey("fk", "t", null!, "o", null!)
        .AddForeignKey("fk", "t", (string)null!, "o", (string)null!);

    [Fact(DisplayName = "an untyped null in the column and the referenced-column position binds to the five-string "
        + "member, which refuses it")]
    public void Untyped_nulls_bind_to_the_published_member()
    {
        var builder = ForeignKeyNodes.Builder();

        var untyped = Assert.Throws<ArgumentNullException>(() => builder.AddForeignKey("fk", "t", null!, "o", null!));
        var typed = Assert.Throws<ArgumentNullException>(
            () => builder.AddForeignKey("fk", "t", (string)null!, "o", (string)null!));

        Assert.Equal("column", untyped.ParamName);
        Assert.Equal("column", typed.ParamName);
        Assert.Empty(builder.Nodes);
    }

    [Fact(DisplayName = "a null as the sixth argument is an absent action of the single-column member")]
    public void A_null_sixth_argument_is_an_action()
    {
        var builder = ForeignKeyNodes.Builder();

        builder.AddForeignKey("fk", "child", "a", "parent", "id", null);

        Assert.Equal(ForeignKeyNodes.Expected(["a"], ["id"]), ForeignKeyNodes.Only(builder));
    }

    [Fact(DisplayName = "a method group of five strings converts to the five-string member, and calling it adds the same node")]
    public void The_method_group_is_the_published_member()
    {
        var builder = ForeignKeyNodes.Builder();
        Func<string, string, string, string, string, MigrationBuilder> group = builder.AddForeignKey;

        var returned = group("fk", "child", "a", "parent", "id");

        Assert.Same(builder, returned);
        Assert.Equal(5, group.Method.GetParameters().Length);
        Assert.Equal(ForeignKeyNodes.Expected(["a"], ["id"]), ForeignKeyNodes.Only(builder));
    }

    [Fact(DisplayName = "the named-argument shapes pick the member by the parameter names")]
    public void Named_arguments_pick_by_name()
    {
        var single = ForeignKeyNodes.Builder();
        var listed = ForeignKeyNodes.Builder();

        single.AddForeignKey(name: "fk", table: "child", column: "a", refTable: "parent", refColumn: "id");
        listed.AddForeignKey(name: "fk", table: "child", columns: ["a"], refTable: "parent", refColumns: ["id"]);

        Assert.Equal(ForeignKeyNodes.Only(single), ForeignKeyNodes.Only(listed));
        Assert.NotNull(Shapes(ForeignKeyNodes.Builder()));
        Assert.NotNull((Func<MigrationBuilder, MigrationBuilder>)NullShapes);
    }
}
