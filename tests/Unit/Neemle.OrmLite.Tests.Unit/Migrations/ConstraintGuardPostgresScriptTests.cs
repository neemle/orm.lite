using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Tests.Unit.Doubles;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

public sealed class ConstraintGuardPostgresScriptTests
{
    private static readonly ColumnRef Column = new("a");

    private static readonly ColumnDef Plain = new("a", new TypeRef(ColumnType.Int32));

    private static DropForeignKey Drop => new("k", "child");

    private static UniqueDef Unique => new("k", [Column]);

    private static CheckDef Check => new("k", new Compare(CompareOp.Greater, Column, new IntLit(0)));

    private static AddForeignKey Key => new("k", "child", [Column], "parent", [new ColumnRef("id")]);

    private static RoutedCatalog ForeignKeyCatalog() => new(text =>
        text.Contains("pg_constraint", StringComparison.Ordinal) ? Doubles.FakeDatabase.Rows([("kind", "f")]) : null);

    private static async Task<IReadOnlyList<Statement>> Plan(RoutedCatalog catalog, Node operation)
    {
        await using var connection = catalog.Connection();
        await using var unit = await PostgresProvider.Instance.Planner!.BeginUnitAsync(connection, [operation], CancellationToken.None);
        return await unit.PlanAsync(operation, new RoutedCatalog.Transaction(connection), CancellationToken.None);
    }

    [Fact(DisplayName = "ORML-507 a foreign key drop after a script member that can give its table a constraint is refused by name, at validation and by the unit, before any read")]
    public async Task Drop_after_a_member_that_can_add_a_constraint_is_refused()
    {
        var members = new Node[]
        {
            new AddConstraint("child", Unique),
            new AddConstraint("child", Check),
            new CreateTable("child", [Plain], [Unique]),
            new CreateTable("child", [new ColumnDef("a", new TypeRef(ColumnType.Int32), false, true)]),
            new AddColumn("child", Plain with { Check = Check }, false),
            new RenameTable("other", "child"),
            new RawSql("postgres", "SELECT 1"),
            new PgDataLiteral("SELECT 1"),
        };

        foreach (var member in members)
        {
            var script = new Script([member, Drop with { IfExists = true }]);
            var catalog = ForeignKeyCatalog();

            var atValidation = Assert.Throws<NotSupportedException>(() => PostgresProvider.Instance.Planner!.Validate([script]));
            var atPlan = await Assert.ThrowsAsync<NotSupportedException>(() => Plan(catalog, script));

            Assert.Equal(atValidation.Message, atPlan.Message);
            Assert.Contains("constraint 'k' of table 'child'", atPlan.Message, StringComparison.Ordinal);
            Assert.Contains($"after {member.Name}, ", atPlan.Message, StringComparison.Ordinal);
            Assert.Contains("nothing was executed", atPlan.Message, StringComparison.Ordinal);
            Assert.Empty(catalog.Executed);
        }
    }

    [Fact(DisplayName = "ORML-643 the refusal of a drop after a plain column add says that it goes by the kind of the earlier member")]
    public void Refusal_states_that_it_goes_by_the_kind_of_the_member()
    {
        var script = new Script([new AddColumn("child", Plain), Drop]);

        var refusal = Assert.Throws<NotSupportedException>(() => PostgresProvider.Instance.Planner!.Validate([script]));

        Assert.Contains("by the kind of that earlier member, whether or not it adds a constraint", refusal.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("can give that table a constraint", refusal.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "ORML-507 the order of nested scripts is followed, so an earlier member of another nested script refuses the drop")]
    public void Nested_earlier_member_refuses_the_drop()
    {
        var script = new Script([new Script([new AddConstraint("child", Unique)]), new Script([new Script([Drop])])]);

        var refusal = Assert.Throws<NotSupportedException>(() => PostgresProvider.Instance.Planner!.Validate([script]));

        Assert.Contains("after AddConstraint, ", refusal.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "ORML-507 a script member that cannot give the dropped key's table a constraint does not refuse the drop")]
    public void Members_that_cannot_add_a_constraint_are_accepted()
    {
        var members = new Node[]
        {
            new CreateTable("other", [Plain], [Unique]),
            new AddColumn("other", Plain),
            new AddConstraint("other", Unique),
            new RenameTable("child", "other"),
            new DropTable("other"),
            new DropColumn("child", "b"),
            new DropConstraint("child", "k", true),
            new DropForeignKey("first", "child"),
            new DropIndex("i"),
            new DropView("v"),
            new DropTrigger("child", "g"),
            new DropFunction("f"),
            new DropSequence("s"),
            new RenameColumn("child", "b", "c"),
            Key,
            new ConvertForeignKeyAction("child", "k", [Column], "parent", [new ColumnRef("id")], ReferentialAction.Cascade, ReferentialAction.NoAction, ReferentialAction.NoAction),
            new CreateIndex("k", "child", [Column], true),
            new ReconcileIndex(new CreateIndex("i", "child", [Column]), [Column]),
            new ReconcileIndexes([new ReconcileIndex(new CreateIndex("i", "child", [Column]), [Column])]),
            new ConvertToLiveOnlyIndex("child", [Column], "deleted_at", "uq", "ix", true, "v1", false),
            new SoftDeleteColumn("child", "v1", false),
            new CreateView("v", new Select([new IntLit(1)], new TableRef("child"))),
            new CreateSequence("s"),
            new SetComment("child", null, "x"),
            new SessionLock(SessionLockOp.Wait, new IntLit(1)),
            new InsertData("child", [Column], [new DataRow([new IntLit(1)])]),
            new InsertSelect("child", [Column], new Select([new ColumnRef("a", new AliasRef("s"))], new TableRef("parent", "s"))),
            new DeleteData("child", "a", [new IntLit(1)]),
            new UpdateData("child", [new Assignment(Column, new IntLit(1))], new BoolLit(true)),
            new DeleteDataWhere("child", new BoolLit(true)),
            new NextValue("s", 1),
        };

        foreach (var member in members)
            Assert.Null(Record.Exception(() => PostgresScriptRules.Refuse(new Script([member, Drop]))));
    }

    [Fact(DisplayName = "ORML-507 table names are compared by the bytes PostgreSQL keeps, cut at a character boundary")]
    public void Table_names_are_compared_as_the_server_keeps_them()
    {
        var shorter = new string('a', 62);
        var full = new string('a', 63);
        Script Spelled(string added, string dropped) => new([new AddConstraint(added, Unique), new DropForeignKey("k", dropped)]);

        Assert.Throws<NotSupportedException>(() => PostgresProvider.Instance.Planner!.Validate([Spelled(full, full + "b")]));
        Assert.Throws<NotSupportedException>(() => PostgresProvider.Instance.Planner!.Validate([Spelled(shorter, shorter + "\u00e9")]));
        Assert.Null(Record.Exception(() => PostgresProvider.Instance.Planner!.Validate([Spelled(shorter, shorter + "b")])));
    }

    [Fact(DisplayName = "ORML-507 a constraint added after the drop, and one added by an operation of its own, leave the drop planned")]
    public async Task Later_members_and_separate_operations_are_planned()
    {
        var dropFirst = ForeignKeyCatalog();
        var afterAdds = ForeignKeyCatalog();

        var script = await Plan(dropFirst, new Script([Drop, new AddConstraint("child", Unique)]));
        var members = await Plan(afterAdds, new Script([new AddConstraint("other", Unique), Key, Drop]));
        PostgresProvider.Instance.Planner!.Validate([new AddConstraint("child", Unique), Drop]);

        Assert.Equal(2, script.Count);
        Assert.Equal("ALTER TABLE \"child\" DROP CONSTRAINT \"k\"", script[0].Text);
        Assert.Equal(3, members.Count);
        Assert.Equal("ALTER TABLE \"child\" DROP CONSTRAINT \"k\"", members[2].Text);
        Assert.Single(dropFirst.Executed);
        Assert.Single(afterAdds.Executed);
    }
}
