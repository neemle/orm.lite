using System.Reflection;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// ORML-277 on the Unit tier: the three conditional constraint forms of MigrationBuilder build the nodes they name, the
// operations are classified (the guarded add reversible with the guarded drop as its inverse, the two drops lossy), and no
// new member takes statement text.
public sealed class ConstraintGuardBuilderTests
{
    private static MigrationBuilder Builder() => new(PostgresProvider.Instance);

    private static Node Only(Action<MigrationBuilder> form)
    {
        var builder = Builder();
        form(builder);
        return Assert.Single(builder.Nodes);
    }

    [Fact(DisplayName = "ifNotExists on the single-column member sets the flag on the node, and omitted or false leaves the node exactly as before")]
    public void Single_column_flag()
    {
        var guarded = Assert.IsType<AddForeignKey>(Only(b => b.AddForeignKeyWithActions("fk", "child", "a", "parent", "id", ReferentialAction.Cascade, ReferentialAction.SetNull, ifNotExists: true)));
        var plain = Assert.IsType<AddForeignKey>(Only(b => b.AddForeignKeyWithActions("fk", "child", "a", "parent", "id", ReferentialAction.Cascade, ReferentialAction.SetNull)));
        var explicitFalse = Assert.IsType<AddForeignKey>(Only(b => b.AddForeignKeyWithActions("fk", "child", "a", "parent", "id", ReferentialAction.Cascade, ReferentialAction.SetNull, false)));

        Assert.True(guarded.IfNotExists);
        Assert.False(plain.IfNotExists);
        Assert.Equal(plain, explicitFalse);
        Assert.Equal(plain with { IfNotExists = true }, guarded);
        Assert.NotEqual(plain, guarded);
    }

    [Fact(DisplayName = "ifNotExists on the column-list member sets the flag, and a named ifNotExists binds to the long members only")]
    public void Column_list_flag()
    {
        var guarded = Assert.IsType<AddForeignKey>(Only(b => b.AddCompositeForeignKey("fk", "child", ["a", "b"], "parent", ["x", "y"], ifNotExists: true)));
        var single = Assert.IsType<AddForeignKey>(Only(b => b.AddForeignKeyWithActions("fk", "child", "a", "parent", "id", ifNotExists: true)));

        Assert.True(guarded.IfNotExists);
        Assert.Null(guarded.OnDelete);
        Assert.True(single.IfNotExists);
        Assert.Equal(2, guarded.Columns.Count);
    }

    [Fact(DisplayName = "the five-string member keeps its shape, and the two long members end with ifNotExists after both actions")]
    public void Shapes()
    {
        var members = typeof(MigrationBuilder).GetMethods()
            .Where(m => m.Name is nameof(MigrationBuilder.AddForeignKey) or "AddForeignKeyWithActions"
                or "AddCompositeForeignKey").ToList();

        Assert.Equal(3, members.Count);
        Assert.Single(members, m => m.GetParameters().Length == 5);
        foreach (var long_ in members.Where(m => m.GetParameters().Length == 8))
            Assert.Equal(["onDelete", "onUpdate", "ifNotExists"], long_.GetParameters().Skip(5).Select(p => p.Name));
        Assert.Equal(2, members.Count(m => m.GetParameters().Length == 8));
    }

    [Fact(DisplayName = "DropForeignKey keeps its two-argument form, and DropForeignKeyGuarded states ifExists")]
    public void Drop_foreign_key()
    {
        var bare = Assert.IsType<DropForeignKey>(Only(b => b.DropForeignKey("fk", "child")));
        var guarded = Assert.IsType<DropForeignKey>(Only(b => b.DropForeignKeyGuarded("fk", "child", true)));
        var strict = Assert.IsType<DropForeignKey>(Only(b => b.DropForeignKeyGuarded("fk", "child", false)));

        Assert.False(bare.IfExists);
        Assert.True(guarded.IfExists);
        Assert.Equal(bare, strict);
        Assert.Equal(new DropForeignKey("fk", "child"), bare);
    }

    [Fact(DisplayName = "DropConstraint takes the table first and then the name, and records both with the flag")]
    public void Drop_constraint_order()
    {
        var node = Assert.IsType<DropConstraint>(Only(b => b.DropConstraint("child", "uq_child", true)));

        Assert.Equal("child", node.Table);
        Assert.Equal("uq_child", node.Constraint);
        Assert.True(node.IfExists);
        Assert.False(Assert.IsType<DropConstraint>(Only(b => b.DropConstraint("child", "uq_child", false))).IfExists);
        Assert.Equal(["table", "name", "ifExists"], typeof(MigrationBuilder).GetMethod(nameof(MigrationBuilder.DropConstraint))!.GetParameters().Select(p => p.Name));
    }

    [Fact(DisplayName = "the builder members return the builder, and no new member takes a parameter that could carry statement text")]
    public void No_statement_text()
    {
        var builder = Builder();
        Assert.Same(builder, builder.DropConstraint("t", "c", true));
        Assert.Same(builder, builder.DropForeignKeyGuarded("c", "t", true));
        Assert.Same(builder, builder.AddForeignKeyWithActions("fk", "t", "a", "p", "id", ifNotExists: true));

        MethodInfo[] added =
        [
            typeof(MigrationBuilder).GetMethod(nameof(MigrationBuilder.DropConstraint))!,
            .. typeof(MigrationBuilder).GetMethods().Where(m => m.Name == "DropForeignKeyGuarded" && m.GetParameters().Length == 3),
            .. typeof(MigrationBuilder).GetMethods().Where(m => m.Name is "AddForeignKeyWithActions" or "AddCompositeForeignKey" && m.GetParameters().Length == 8),
        ];
        Assert.Equal(4, added.Length);
        Assert.DoesNotContain(added.SelectMany(m => m.GetParameters()), p => p.Name is "sql" or "text" or "statement" or "definition");
    }

    [Fact(DisplayName = "the new node reports its capability, has no children, and the guarded add and the three drops ask for what they need")]
    public void Requirements()
    {
        Assert.Equal([Capability.AlterConstraint], new DropConstraint("t", "c").Requires());
        Assert.Equal([Capability.AlterConstraint], new DropForeignKey("c", "t") { IfExists = true }.Requires());
        Assert.Empty(new DropConstraint("t", "c").Children());
        var add = Assert.IsType<AddForeignKey>(Only(b => b.AddForeignKey("fk", "t", "a", "p", "id")));
        Assert.Equal([Capability.AlterConstraint], add.Requires());
        Assert.Equal([Capability.AlterConstraint, Capability.CatalogGuard], (add with { IfNotExists = true }).Requires());
        Assert.False(new DropConstraint("t", "c").IfExists);
    }

    [Fact(DisplayName = "the guarded add has no inverse and is not reversible: whether it added the key is decided at run time, and a rollback must not drop a key it did not create; the plain add keeps the plain inverse")]
    public void Inverse_of_the_add()
    {
        var guarded = Only(b => b.AddForeignKeyWithActions("fk", "child", "a", "parent", "id", ifNotExists: true));
        var plain = Only(b => b.AddForeignKey("fk", "child", "a", "parent", "id"));

        Assert.True(MigrationOps.ClassOf(guarded) == OpClass.Unknown);
        Assert.Null(MigrationOps.Inverse(guarded));
        Assert.True(MigrationOps.ClassOf(plain) == OpClass.Reversible);
        Assert.Equal(new DropForeignKey("fk", "child"), MigrationOps.Inverse(plain));
        Assert.Null(MigrationOps.DeriveDown([guarded]));
        Assert.Null(MigrationOps.DeriveDown([plain, guarded]));
    }

    [Fact(DisplayName = "DropConstraint and both drop forms are lossy with no inverse, so a migration holding one has no derived Down")]
    public void Drops_are_lossy()
    {
        Node[] drops = [new DropConstraint("t", "c"), new DropConstraint("t", "c", true), new DropForeignKey("c", "t") { IfExists = true }];

        foreach (var drop in drops)
        {
            Assert.True(MigrationOps.ClassOf(drop) == OpClass.Lossy, drop.ToString());
            Assert.Null(MigrationOps.Inverse(drop));
            Assert.Null(MigrationOps.DeriveDown([drop]));
        }
    }

    [Fact(DisplayName = "no Down is derived for a guarded add: a Reversible declaration without a Down of its own is the existing finding, as for a drop, and an explicit Down or Irreversible is accepted")]
    public void Down_and_audit()
    {
        var builder = Builder();
        builder.AddForeignKeyWithActions("fk", "child", "a", "parent", "id", ifNotExists: true);
        var drop = Builder().DropConstraint("child", "uq", true).Nodes;

        Assert.Null(MigrationOps.DeriveDown(builder.Nodes));
        Assert.Equal(
            ReversibilityFinding.DeclaredReversibleButNotInvertible,
            MigrationOps.Audit(builder.Nodes, Reversibility.Reversible, hasDownOverride: false));
        Assert.Equal(ReversibilityFinding.None, MigrationOps.Audit(builder.Nodes, Reversibility.Reversible, hasDownOverride: true));
        Assert.Equal(ReversibilityFinding.None, MigrationOps.Audit(builder.Nodes, Reversibility.Irreversible, hasDownOverride: false));
        Assert.Equal(
            ReversibilityFinding.DeclaredReversibleButNotInvertible,
            MigrationOps.Audit(drop, Reversibility.Reversible, hasDownOverride: false));
        Assert.Equal(ReversibilityFinding.None, MigrationOps.Audit(drop, Reversibility.Irreversible, hasDownOverride: false));
    }

    [Fact(DisplayName = "the visitor reaches DropConstraint through Accept")]
    public void Visitor()
    {
        var node = new DropConstraint("t", "c", true);
        var sql = PostgresProvider.Instance.CreateSerializer().Serialize(node).Text;

        Assert.Equal("ALTER TABLE \"t\" DROP CONSTRAINT IF EXISTS \"c\"", sql);
    }
}
