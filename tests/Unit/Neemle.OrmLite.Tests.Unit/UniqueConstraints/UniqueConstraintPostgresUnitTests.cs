using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Tests.Unit.Doubles;

namespace Neemle.OrmLite.Tests.Unit.UniqueConstraints;

// ORML-286 on the Unit tier, PostgreSQL side: the unit reads the constraint from the catalogue inside its own transaction for a
// guarded AddConstraint (as it does for a guarded AddForeignKey) and for a kind-checked DropConstraint, and plans the
// unguarded statement. The server itself is the Integration tier's.
public sealed class UniqueConstraintPostgresUnitTests
{
    private static AddConstraint Add(bool guarded, string name = "uq", string table = "child") =>
        new(table, new UniqueDef(name, [new ColumnRef("b"), new ColumnRef("a")])) { IfNotExists = guarded };

    private const string AddText = "ALTER TABLE \"child\" ADD CONSTRAINT \"uq\" UNIQUE (\"b\", \"a\")";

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

    [Fact(DisplayName = "a guarded add of an absent name plans exactly the ADD CONSTRAINT UNIQUE statement, columns in the order written, after one read that quotes the table and escapes the name")]
    public async Task Guarded_absent_plans_the_add()
    {
        var catalog = Catalog(null);

        var plan = await Plan(catalog, Add(guarded: true, "o'brien \"uq\"", "ch\"ild"));

        Assert.Equal("ALTER TABLE \"ch\"\"ild\" ADD CONSTRAINT \"o'brien \"\"uq\"\"\" UNIQUE (\"b\", \"a\")", Assert.Single(plan).Text);
        var read = Assert.Single(catalog.Executed);
        Assert.Contains("'o''brien \"uq\"'", read, StringComparison.Ordinal);
        Assert.DoesNotContain("DO ", read, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a plain add reads nothing and is the ADD statement; the guarded add of a foreign key still reads once and plans nothing when present")]
    public async Task Plain_add_reads_nothing_and_the_foreign_key_guard_still_works()
    {
        var catalog = Catalog("u");
        var key = new AddForeignKey("fk", "child", [new ColumnRef("a")], "parent", [new ColumnRef("id")]) { IfNotExists = true };

        Assert.Equal(AddText, Assert.Single(await Plan(catalog, Add(guarded: false))).Text);
        Assert.Empty(catalog.Executed);
        Assert.Empty(await Plan(catalog, key));
        Assert.Single(catalog.Executed);
        Assert.Single(await Plan(Catalog(null), key));
    }

    [Fact(DisplayName = "two guarded adds read twice, in order, each decided by the read made when it is planned")]
    public async Task Each_guarded_add_reads_in_order()
    {
        var catalog = Catalog(null);
        await using var connection = catalog.Connection();
        var first = Add(true, "one");
        var second = Add(true, "two");
        await using var unit = await PostgresProvider.Instance.Planner!.BeginUnitAsync(connection, [first, second], CancellationToken.None);
        var tx = new RoutedCatalog.Transaction(connection);

        var added = await unit.PlanAsync(first, tx, CancellationToken.None);
        catalog.Route = _ => Doubles.FakeDatabase.Rows([("kind", "u")]);
        var skipped = await unit.PlanAsync(second, tx, CancellationToken.None);

        Assert.Single(added);
        Assert.Empty(skipped);
        Assert.Contains("'one'", catalog.Executed[0], StringComparison.Ordinal);
        Assert.Contains("'two'", catalog.Executed[1], StringComparison.Ordinal);
    }

    private static DropConstraint DropUnique(bool ifExists = false) =>
        new("child", "uq", ifExists) { OnlyKind = CatalogConstraintKind.Unique };

    [Fact(DisplayName = "the kind-checked drop of a unique constraint reads the constraint first and drops it, absent or not, with the text a drop always had")]
    public async Task Only_kind_drop_of_its_kind()
    {
        var present = Catalog("u");
        var absent = Catalog(null);

        Assert.Equal("ALTER TABLE \"child\" DROP CONSTRAINT \"uq\"", Assert.Single(await Plan(present, DropUnique())).Text);
        Assert.Equal("ALTER TABLE \"child\" DROP CONSTRAINT IF EXISTS \"uq\"", Assert.Single(await Plan(absent, DropUnique(true))).Text);
        Assert.Equal("ALTER TABLE \"child\" DROP CONSTRAINT \"uq\"", Assert.Single(await Plan(absent, DropUnique())).Text);
        Assert.Contains("pg_constraint", Assert.Single(present.Executed), StringComparison.Ordinal);
    }

    [Theory(DisplayName = "the kind-checked drop refuses by name a constraint of another kind, with or without ifExists, before any statement, pointing at DropConstraint (AlterColumn for NOT NULL)")]
    [InlineData("f")]
    [InlineData("c")]
    [InlineData("p")]
    [InlineData("x")]
    [InlineData("t")]
    [InlineData("n")]
    public async Task Only_kind_refuses_other_kinds(string kind)
    {
        foreach (var ifExists in new[] { false, true })
        {
            var catalog = Catalog(kind);
            var refusal = await Assert.ThrowsAsync<InvalidOperationException>(() => Plan(catalog, DropUnique(ifExists)));

            Assert.Contains("no unique constraint named 'uq'", refusal.Message, StringComparison.Ordinal);
            Assert.Contains(kind == "n" ? "AlterColumn" : "DropConstraint", refusal.Message, StringComparison.Ordinal);
            Assert.Contains("Nothing was changed", refusal.Message, StringComparison.Ordinal);
        }
        Assert.Single(await Plan(Catalog(kind), new DropConstraint("child", "uq", true)));
    }

    [Fact(DisplayName = "the DropForeignKey refusal words are the ones it always had")]
    public async Task Drop_foreign_key_words_unchanged()
    {
        var refusal = await Assert.ThrowsAsync<InvalidOperationException>(() => Plan(Catalog("u"), new DropForeignKey("k", "child")));

        Assert.Equal(
            "table 'child' has no foreign key constraint named 'k': the constraint of that name is a Unique one, and DropForeignKey drops foreign keys only; "
            + "use DropConstraint to drop a constraint of any kind. Nothing was changed.",
            refusal.Message);
    }

    [Fact(DisplayName = "validation accepts the guarded add and the kind-checked drop at the top level and sends no command; a guarded add in a script is refused by name")]
    public void Validate()
    {
        PostgresProvider.Instance.Planner!.Validate([Add(true), DropUnique(true), Add(false)]);

        var refusal = Assert.Throws<InvalidOperationException>(() => PostgresProvider.Instance.Planner!.Validate([new Script([Add(true)])]));

        Assert.Contains("AddConstraint cannot be a member of a Script", refusal.Message, StringComparison.Ordinal);
    }
}
