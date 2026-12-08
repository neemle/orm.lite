using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// ORML-278 on the Unit tier: a foreign key stays reversible in every form, and its derived inverse is the drop of the
// constraint, whatever its columns and actions.
public sealed class ForeignKeyInverseTests
{
    public static TheoryData<string, Action<MigrationBuilder>> Forms() => new()
    {
        { "the five-string member", b => b.AddForeignKey("fk", "child", "a", "parent", "id") },
        { "the single-column member with actions", b => b.AddForeignKeyWithActions("fk", "child", "a", "parent", "id", ReferentialAction.Cascade, ReferentialAction.SetNull) },
        { "the column-list member", b => b.AddCompositeForeignKey("fk", "child", ["a", "b"], "parent", ["x", "y"], ReferentialAction.Cascade) },
        { "the column-list member with both actions", b => b.AddCompositeForeignKey("fk", "child", ["a", "b", "c"], "parent", ["x", "y", "z"], ReferentialAction.Restrict, ReferentialAction.NoAction) },
    };

    [Theory(DisplayName = "the operation is reversible and its inverse is the drop of the constraint on the same table")]
    [MemberData(nameof(Forms))]
    public void Class_and_inverse(string form, Action<MigrationBuilder> build)
    {
        var builder = ForeignKeyNodes.Builder();
        build(builder);
        var node = ForeignKeyNodes.Only(builder);

        Assert.True(MigrationOps.ClassOf(node) == OpClass.Reversible, form);
        Assert.Equal(new DropForeignKey("fk", "child"), MigrationOps.Inverse(node));
    }

    [Fact(DisplayName = "the Down derived for a migration holding the keys drops them in the reverse order, and a drop of one is not derivable")]
    public void Down_is_derived()
    {
        var builder = ForeignKeyNodes.Builder();
        builder
            .AddForeignKeyWithActions("one", "child", "a", "parent", "id", ReferentialAction.Cascade)
            .AddCompositeForeignKey("two", "child", ["b", "c"], "parent", ["x", "y"], ReferentialAction.SetNull, ReferentialAction.Cascade);

        var down = MigrationOps.DeriveDown(builder.Nodes);

        Assert.Equal<Node>([new DropForeignKey("two", "child"), new DropForeignKey("one", "child")], down!);
        Assert.Null(MigrationOps.DeriveDown([.. builder.Nodes, new DropForeignKey("three", "child")]));
    }

    [Fact(DisplayName = "an Up with the new forms and no Down of its own is audited as reversible")]
    public void The_audit_finds_it_reversible()
    {
        var builder = ForeignKeyNodes.Builder();
        builder.AddCompositeForeignKey("fk", "child", ["a", "b"], "parent", ["x", "y"], ReferentialAction.Cascade);

        Assert.Equal(
            ReversibilityFinding.None, MigrationOps.Audit(builder.Nodes, Reversibility.Reversible, hasDownOverride: false));
        Assert.Equal(
            ReversibilityFinding.DeclaredIrreversibleButInvertible,
            MigrationOps.Audit(builder.Nodes, Reversibility.Irreversible, hasDownOverride: false));
    }
}
