using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Tests.Unit.Doubles;

namespace Neemle.OrmLite.Tests.Unit.CheckConstraints;

// ORML-281 on the Unit tier, PostgreSQL side: the unit reads the constraint from the catalogue inside its own transaction for a
// guarded AddConstraint over a check and for a DropConstraint restricted to the check kind, and plans the unguarded statement.
// The server itself is the Integration tier's.
public sealed class CheckConstraintPostgresUnitTests
{
    private static AddConstraint Add(bool guarded, string name = "ck", string table = "child") =>
        new(table, new CheckDef(name, new Compare(CompareOp.Greater, new ColumnRef("a"), new IntLit(0)))) { IfNotExists = guarded };

    private const string AddText = "ALTER TABLE \"child\" ADD CONSTRAINT \"ck\" CHECK (\"a\" > 0)";

    private static RoutedCatalog Catalog(string? kind) => new(text =>
        kind is not null && text.Contains("pg_constraint", StringComparison.Ordinal)
            ? Doubles.FakeDatabase.Rows([("kind", kind)])
            : null);

    private static async Task<IReadOnlyList<Statement>> Plan(RoutedCatalog catalog, params Node[] operations)
    {
        await using var connection = catalog.Connection();
        await using var unit = await PostgresProvider.Instance.Planner!.BeginUnitAsync(connection, operations, CancellationToken.None);
        var tx = new RoutedCatalog.Transaction(connection);
        var planned = new List<Statement>();
        foreach (var operation in operations) planned.AddRange(await unit.PlanAsync(operation, tx, CancellationToken.None));
        await unit.VerifyAsync(tx, CancellationToken.None);
        return planned;
    }

    [Theory(DisplayName = "a guarded add of a name the table carries, of any kind, plans nothing after one catalogue read")]
    [InlineData("f")]
    [InlineData("u")]
    [InlineData("p")]
    [InlineData("c")]
    public async Task Guarded_present_plans_nothing(string kind)
    {
        var catalog = Catalog(kind);

        Assert.Empty(await Plan(catalog, Add(guarded: true)));
        Assert.Contains("pg_constraint", Assert.Single(catalog.Executed), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a guarded add of an absent name plans exactly the ADD CONSTRAINT CHECK statement after one read that quotes the table and escapes the name; a plain add reads nothing")]
    public async Task Guarded_absent_plans_the_add()
    {
        var catalog = Catalog(null);

        var plan = await Plan(catalog, Add(guarded: true, "o'brien \"ck\"", "ch\"ild"));

        Assert.Equal("ALTER TABLE \"ch\"\"ild\" ADD CONSTRAINT \"o'brien \"\"ck\"\"\" CHECK (\"a\" > 0)", Assert.Single(plan).Text);
        var read = Assert.Single(catalog.Executed);
        Assert.Contains("'o''brien \"ck\"'", read, StringComparison.Ordinal);
        Assert.DoesNotContain("DO ", read, StringComparison.Ordinal);
        var plain = Catalog("c");
        Assert.Equal(AddText, Assert.Single(await Plan(plain, Add(guarded: false))).Text);
        Assert.Empty(plain.Executed);
    }

    private static DropConstraint DropCheck(bool ifExists = false) =>
        new("child", "ck", ifExists) { OnlyKind = CatalogConstraintKind.Check };

    [Fact(DisplayName = "the check-only drop reads the constraint first and drops it, absent or not, with the text a drop always had")]
    public async Task Only_kind_drop_of_its_kind()
    {
        var present = Catalog("c");
        var absent = Catalog(null);

        Assert.Equal("ALTER TABLE \"child\" DROP CONSTRAINT \"ck\"", Assert.Single(await Plan(present, DropCheck())).Text);
        Assert.Equal("ALTER TABLE \"child\" DROP CONSTRAINT IF EXISTS \"ck\"", Assert.Single(await Plan(absent, DropCheck(true))).Text);
        Assert.Equal("ALTER TABLE \"child\" DROP CONSTRAINT \"ck\"", Assert.Single(await Plan(absent, DropCheck())).Text);
        Assert.Contains("pg_constraint", Assert.Single(present.Executed), StringComparison.Ordinal);
    }

    [Theory(DisplayName = "the check-only drop refuses by name a constraint of another kind, with or without ifExists, before any statement, pointing at DropConstraint (AlterColumn for NOT NULL)")]
    [InlineData("f")]
    [InlineData("u")]
    [InlineData("p")]
    [InlineData("x")]
    [InlineData("n")]
    public async Task Only_kind_refuses_other_kinds(string kind)
    {
        foreach (var ifExists in new[] { false, true })
        {
            var catalog = Catalog(kind);
            var refusal = await Assert.ThrowsAsync<InvalidOperationException>(() => Plan(catalog, DropCheck(ifExists)));

            Assert.Contains("no check constraint named 'ck'", refusal.Message, StringComparison.Ordinal);
            Assert.Contains(kind == "n" ? "AlterColumn" : "DropConstraint", refusal.Message, StringComparison.Ordinal);
            Assert.Contains("Nothing was changed", refusal.Message, StringComparison.Ordinal);
        }
        Assert.Single(await Plan(Catalog(kind), new DropConstraint("child", "ck", true)));
    }

    [Fact(DisplayName = "validation accepts the guarded add and the check-only drop at the top level and sends no command; the same in a script are refused by name")]
    public void Validate()
    {
        PostgresProvider.Instance.Planner!.Validate([Add(true), DropCheck(true), Add(false)]);

        var guarded = Assert.Throws<InvalidOperationException>(() => PostgresProvider.Instance.Planner!.Validate([new Script([Add(true)])]));
        var drop = Assert.Throws<InvalidOperationException>(() => PostgresProvider.Instance.Planner!.Validate([new Script([DropCheck()])]));

        Assert.Contains("AddConstraint cannot be a member of a Script", guarded.Message, StringComparison.Ordinal);
        Assert.Contains("DropConstraint cannot be a member of a Script", drop.Message, StringComparison.Ordinal);
    }
}
