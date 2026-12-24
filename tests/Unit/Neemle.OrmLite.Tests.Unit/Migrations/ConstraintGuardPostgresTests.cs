using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Tests.Unit.Doubles;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// ORML-277 on the Unit tier, PostgreSQL side: the unit of a migration reads the constraint from the catalogue inside its
// own transaction for a guarded add and for nothing else; validation of the run renders the unguarded form and reads
// nothing; the catalogue lookup maps the four constraint kinds. The server itself is the Integration tier's.
public sealed class ConstraintGuardPostgresTests
{
    private static AddForeignKey Guarded(string name = "fk", string table = "child") =>
        new(name, table, [new ColumnRef("a")], "parent", [new ColumnRef("id")]) { IfNotExists = true };

    private const string AddText = "ALTER TABLE \"child\" ADD CONSTRAINT \"fk\" FOREIGN KEY (\"a\") REFERENCES \"parent\" (\"id\")";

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

    [Theory(DisplayName = "a constraint of that name on the table, of any kind, plans nothing")]
    [InlineData("f")]
    [InlineData("u")]
    [InlineData("p")]
    [InlineData("c")]
    public async Task Present_plans_nothing(string kind)
    {
        var catalog = Catalog(kind);

        Assert.Empty(await Plan(catalog, Guarded()));
        Assert.Single(catalog.Executed);
    }

    [Fact(DisplayName = "no such constraint plans exactly the ADD statement, unguarded, after one catalogue read that quotes the table and escapes the name")]
    public async Task Absent_plans_the_add()
    {
        var catalog = Catalog(null);

        var plan = await Plan(catalog, Guarded("o'brien \"fk\"", "ch\"ild"));

        Assert.Equal(
            "ALTER TABLE \"ch\"\"ild\" ADD CONSTRAINT \"o'brien \"\"fk\"\"\" FOREIGN KEY (\"a\") REFERENCES \"parent\" (\"id\")",
            Assert.Single(plan).Text);
        var read = Assert.Single(catalog.Executed);
        Assert.Contains("pg_constraint", read, StringComparison.Ordinal);
        Assert.Contains("'o''brien \"fk\"'", read, StringComparison.Ordinal);
        Assert.Contains("to_regclass(", read, StringComparison.Ordinal);
        Assert.Contains("ch\"\"ild", read, StringComparison.Ordinal);
        Assert.Contains("'p'", read, StringComparison.Ordinal);
        Assert.Contains("'c'", read, StringComparison.Ordinal);
        Assert.DoesNotContain("DO ", read, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "an operation that is not a guarded add is planned exactly as before and sends no catalogue command")]
    public async Task Unguarded_operations_read_nothing()
    {
        var catalog = Catalog("f");

        var plain = await Plan(catalog, Guarded() with { IfNotExists = false });
        var drop = await Plan(catalog, new DropConstraint("child", "uq", true));

        Assert.Equal(AddText, Assert.Single(plain).Text);
        Assert.Equal("ALTER TABLE \"child\" DROP CONSTRAINT IF EXISTS \"uq\"", Assert.Single(drop).Text);
        Assert.Empty(catalog.Executed);
    }

    [Fact(DisplayName = "DropForeignKey reads the constraint first and drops a foreign key, absent or not, with the text it always had")]
    public async Task Drop_foreign_key_of_a_foreign_key()
    {
        var present = Catalog("f");
        var absent = Catalog(null);

        Assert.Equal("ALTER TABLE \"child\" DROP CONSTRAINT \"fk\"", Assert.Single(await Plan(present, new DropForeignKey("fk", "child"))).Text);
        Assert.Equal("ALTER TABLE \"child\" DROP CONSTRAINT IF EXISTS \"fk\"", Assert.Single(await Plan(absent, new DropForeignKey("fk", "child") { IfExists = true })).Text);
        Assert.Equal("ALTER TABLE \"child\" DROP CONSTRAINT \"fk\"", Assert.Single(await Plan(absent, new DropForeignKey("fk", "child"))).Text);
        Assert.Contains("pg_constraint", Assert.Single(present.Executed), StringComparison.Ordinal);
    }

    [Theory(DisplayName = "DropForeignKey refuses by name a constraint of another kind, with or without ifExists, before any statement; DropConstraint drops it")]
    [InlineData("u")]
    [InlineData("c")]
    [InlineData("p")]
    [InlineData("x")]
    [InlineData("t")]
    [InlineData("n")]
    public async Task Drop_foreign_key_refuses_other_kinds(string kind)
    {
        foreach (var ifExists in new[] { false, true })
        {
            var refusal = await Assert.ThrowsAsync<InvalidOperationException>(
                () => Plan(Catalog(kind), new DropForeignKey("k", "child") { IfExists = ifExists }));

            Assert.Contains("no foreign key constraint named 'k'", refusal.Message, StringComparison.Ordinal);
            Assert.Contains(kind == "n" ? "AlterColumn" : "DropConstraint", refusal.Message, StringComparison.Ordinal);
        }
        Assert.Single(await Plan(Catalog(kind), new DropConstraint("child", "k", true)));
    }

    [Fact(DisplayName = "two guarded operations read twice, in order, and each is decided by the read made when it is planned")]
    public async Task Each_guarded_operation_reads_in_order()
    {
        var catalog = Catalog(null);
        await using var connection = catalog.Connection();
        var first = Guarded("one");
        var second = Guarded("two");
        await using var unit = await PostgresProvider.Instance.Planner!.BeginUnitAsync(connection, [first, second], CancellationToken.None);
        var tx = new RoutedCatalog.Transaction(connection);

        var added = await unit.PlanAsync(first, tx, CancellationToken.None);
        catalog.Route = _ => Doubles.FakeDatabase.Rows([("kind", "f")]);
        var skipped = await unit.PlanAsync(second, tx, CancellationToken.None);

        Assert.Single(added);
        Assert.Empty(skipped);
        Assert.Equal(2, catalog.Executed.Count);
        Assert.Contains("'one'", catalog.Executed[0], StringComparison.Ordinal);
        Assert.Contains("'two'", catalog.Executed[1], StringComparison.Ordinal);
    }

    [Fact(DisplayName = "BeginUnitAsync returns the PostgreSQL unit, whose verify and dispose do nothing")]
    public async Task The_unit()
    {
        var catalog = Catalog(null);
        await using var connection = catalog.Connection();

        var unit = await PostgresProvider.Instance.Planner!.BeginUnitAsync(connection, [Guarded()], CancellationToken.None);
        await unit.VerifyAsync(new RoutedCatalog.Transaction(connection), CancellationToken.None);
        await unit.DisposeAsync();

        Assert.Equal("PostgresMigrationUnit", unit.GetType().Name);
        Assert.Empty(catalog.Executed);
    }

    [Fact(DisplayName = "validating a run accepts a guarded add at the top level, renders its unguarded form and sends no command")]
    public void Validate_accepts_the_guarded_add()
    {
        PostgresProvider.Instance.Planner!.Validate([Guarded(), new DropConstraint("t", "c", true), new DropForeignKey("f", "t") { IfExists = true }]);
    }

    [Fact(DisplayName = "a guarded add nested in a script is refused by name at validation, before any transaction")]
    public void Validate_refuses_the_nested_guarded_add()
    {
        var refusal = Assert.Throws<NotSupportedException>(() => PostgresProvider.Instance.Planner!.Validate([new Script([Guarded()])]));

        Assert.Contains("AddForeignKey", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("MigrationRunner", refusal.Message, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "the lookup maps the four contype letters to the four kinds and answers null for no row")]
    [InlineData("p", CatalogConstraintKind.PrimaryKey)]
    [InlineData("f", CatalogConstraintKind.ForeignKey)]
    [InlineData("u", CatalogConstraintKind.Unique)]
    [InlineData("c", CatalogConstraintKind.Check)]
    public async Task Lookup_maps_kinds(string letter, CatalogConstraintKind expected)
    {
        var catalog = Catalog(letter);
        await using var connection = catalog.Connection();

        var found = await new PostgresCatalog(PostgresProvider.Instance, connection).ConstraintAsync("child", "k");

        Assert.Equal(new CatalogConstraint("k", expected), found);
    }

    [Fact(DisplayName = "the lookup answers null when no row matches, and reads only the seven kinds of the catalogue's constraint list")]
    public async Task Lookup_null()
    {
        var catalog = Catalog(null);
        await using var connection = catalog.Connection();

        Assert.Null(await new PostgresCatalog(PostgresProvider.Instance, connection).ConstraintAsync("child", "k"));
        var read = Assert.Single(catalog.Executed);
        Assert.Contains("contype", read, StringComparison.Ordinal);
        Assert.Contains("IN ('p', 'f', 'u', 'c', 'x', 't', 'n')", read, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "an exclusion constraint and a constraint trigger are found by name, so a guarded add over them is a no-op")]
    [InlineData("x", CatalogConstraintKind.Exclusion)]
    [InlineData("t", CatalogConstraintKind.ConstraintTrigger)]
    public async Task Lookup_exclusion_and_trigger(string letter, CatalogConstraintKind expected)
    {
        var catalog = Catalog(letter);
        await using var connection = catalog.Connection();

        Assert.Equal(new CatalogConstraint("k", expected), await new PostgresCatalog(PostgresProvider.Instance, connection).ConstraintAsync("child", "k"));
        Assert.Empty(await Plan(Catalog(letter), Guarded()));
    }

    [Fact(DisplayName = "a NOT NULL constraint row (PostgreSQL 18 and later) is found by name as a kind of its own, so a guarded add over it is a no-op, and a letter the catalogue does not model reads as no constraint")]
    public async Task Lookup_not_null_and_unmodelled_row()
    {
        var catalog = Catalog("n");
        await using var connection = catalog.Connection();
        var other = Catalog("z");
        await using var otherConnection = other.Connection();

        Assert.Equal(new CatalogConstraint("k", CatalogConstraintKind.NotNull), await new PostgresCatalog(PostgresProvider.Instance, connection).ConstraintAsync("child", "k"));
        Assert.Empty(await Plan(Catalog("n"), Guarded()));
        Assert.Null(await new PostgresCatalog(PostgresProvider.Instance, otherConnection).ConstraintAsync("child", "k"));
    }

    [Theory(DisplayName = "ORML-507 a foreign key drop nested in a script is kind-checked against the catalogue")]
    [InlineData("u")]
    [InlineData("c")]
    [InlineData("p")]
    public async Task Nested_drop_is_kind_checked(string kind)
    {
        var script = new Script([new Script([new DropForeignKey("k", "child")])]);

        var refusal = await Assert.ThrowsAsync<InvalidOperationException>(() => Plan(Catalog(kind), script));

        Assert.Contains("no foreign key constraint named 'k'", refusal.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "ORML-507 a foreign key drop nested in a script over a foreign key is planned after one catalogue read")]
    public async Task Nested_drop_of_a_foreign_key_is_planned()
    {
        var catalog = Catalog("f");

        var plan = await Plan(catalog, new Script([new DropForeignKey("k", "child")]));

        Assert.Single(plan);
        Assert.Single(catalog.Executed);
    }

    [Fact(DisplayName = "ORML-507 a guarded foreign key add in a script is refused by the same reason on both providers")]
    public void Nested_guarded_add_is_refused_on_both_providers()
    {
        foreach (var provider in new ISqlProvider[] { PostgresProvider.Instance, Neemle.OrmLite.Sqlite.SqliteProvider.Instance })
        {
            var refusal = Assert.Throws<NotSupportedException>(() => DdlCompiler.Validate(new Script([Guarded()]), provider));

            Assert.Contains("AddForeignKey cannot be a member of a Script", refusal.Message, StringComparison.Ordinal);
            DdlCompiler.Validate(new Script([Guarded() with { IfNotExists = false }]), provider);
        }
    }
}
