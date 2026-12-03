using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Sqlite;
using Neemle.OrmLite.Tests.Unit.Doubles;

namespace Neemle.OrmLite.Tests.Unit.CheckConstraints;

// ORML-281 on the Unit tier, SQLite side: the plan of AddConstraint over a check (plain and guarded) and of the check-only
// DropConstraint against a scripted catalogue (what the catalogue says is the stored text of the table). The table is rebuilt on a
// real database in the Integration tier; here the statement list the planner returns is the subject.
public sealed class CheckConstraintSqlitePlanTests
{
    private const string Stored =
        "CREATE TABLE \"t\" (\"id\" integer NOT NULL, \"a\" integer CONSTRAINT ck_inl CHECK (\"a\" < 100) NOT NULL, \"b\" integer CONSTRAINT uq_inl UNIQUE, "
        + "CONSTRAINT \"pk_t\" PRIMARY KEY (\"id\"), CONSTRAINT uq_b UNIQUE (\"b\"), CONSTRAINT ck_a CHECK (\"a\" > 0), "
        + "CONSTRAINT \"Fk_A\" FOREIGN KEY (\"a\") REFERENCES \"p\" (\"id\"))";

    private static readonly (string Name, string Type, bool NotNull, int Key)[] Columns =
        [("id", "integer", true, 1), ("a", "integer", true, 0), ("b", "integer", false, 0)];

    private static RoutedCatalog Catalog(string? tableSql = Stored)
    {
        var catalog = new RoutedCatalog(_ => null);
        catalog.Route = text =>
        {
            if (text.Contains("table_xinfo", StringComparison.Ordinal))
                return tableSql is null ? null : Doubles.FakeDatabase.Rows(Columns.Select((c, i) => new (string, object?)[]
                {
                    ("cid", (long)i), ("name", c.Name), ("type", c.Type), ("notnull", c.NotNull ? 1L : 0L), ("dflt_value", null),
                    ("pk", (long)c.Key), ("hidden", 0L),
                }).ToArray());
            if (!text.Contains("sqlite_schema", StringComparison.Ordinal) || tableSql is null) return null;
            return Doubles.FakeDatabase.Rows([("type", "table"), ("name", "t"), ("tbl_name", "t"), ("sql", tableSql)]);
        };
        return catalog;
    }

    private static async Task<List<string>> Plan(RoutedCatalog catalog, Node operation)
    {
        await using var connection = catalog.Connection();
        await using var unit = await SqliteProvider.Instance.Planner.BeginUnitAsync(connection, [operation], CancellationToken.None);
        var planned = await unit.PlanAsync(operation, new RoutedCatalog.Transaction(connection), CancellationToken.None);
        return planned.Select(s => s.Text).ToList();
    }

    private static AddConstraint Add(string name = "ck_new", bool guarded = false) =>
        new("t", new CheckDef(name, new Compare(CompareOp.Greater, new ColumnRef("b"), new IntLit(5)))) { IfNotExists = guarded };

    [Fact(DisplayName = "a plain add is one rebuild whose CREATE TABLE keeps every stored definition and ends with the new CHECK definition")]
    public async Task Plain_add_appends_the_definition()
    {
        var plan = await Plan(Catalog(), Add());

        Assert.StartsWith("CREATE TABLE \"t__orm_rebuild\" (", plan[0], StringComparison.Ordinal);
        Assert.EndsWith("CONSTRAINT \"Fk_A\" FOREIGN KEY (\"a\") REFERENCES \"p\" (\"id\"), CONSTRAINT \"ck_new\" CHECK (\"b\" > 5))", plan[0], StringComparison.Ordinal);
        Assert.Contains("CONSTRAINT ck_inl CHECK (\"a\" < 100)", plan[0], StringComparison.Ordinal);
        Assert.Contains(plan, text => text.StartsWith("INSERT INTO \"t__orm_rebuild\"", StringComparison.Ordinal));
        Assert.Contains("DROP TABLE IF EXISTS \"t\"", plan);
    }

    [Theory(DisplayName = "a guarded add whose name the table carries, of any kind, table level or inline, plans nothing and rebuilds nothing, as SQLite compares names")]
    [InlineData("pk_t")]
    [InlineData("uq_b")]
    [InlineData("ck_a")]
    [InlineData("CK_A")]
    [InlineData("ck_inl")]
    [InlineData("fk_a")]
    public async Task Guarded_add_present(string name) => Assert.Empty(await Plan(Catalog(), Add(name, guarded: true)));

    [Fact(DisplayName = "a guarded add whose name is absent is the same rebuild as the plain add")]
    public async Task Guarded_add_absent() => Assert.Equal(await Plan(Catalog(), Add()), await Plan(Catalog(), Add(guarded: true)));

    [Theory(DisplayName = "a plain add of a name the table already carries (any kind, table level or inline, any ASCII case) is refused and plans nothing")]
    [InlineData("ck_a")]
    [InlineData("CK_INL")]
    [InlineData("uq_b")]
    [InlineData("PK_T")]
    [InlineData("fk_a")]
    public async Task Plain_add_refused_on_a_present_name(string name)
    {
        var refusal = await Assert.ThrowsAsync<InvalidOperationException>(() => Plan(Catalog(), Add(name)));

        Assert.Contains("already has a constraint named", refusal.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "an absent table is the rebuild's own error, plain or guarded")]
    public async Task Absent_table()
    {
        foreach (var guarded in new[] { false, true })
            Assert.Contains("table 't' does not exist", (await Assert.ThrowsAsync<InvalidOperationException>(() => Plan(Catalog(null), Add(guarded: guarded)))).Message, StringComparison.Ordinal);
    }

    private static DropConstraint DropCheck(string name, bool ifExists = false) =>
        new("t", name, ifExists) { OnlyKind = CatalogConstraintKind.Check };

    [Fact(DisplayName = "the check-only drop of a table-level check is one rebuild that lacks exactly that definition")]
    public async Task Only_kind_drops_a_table_level_check()
    {
        var plan = await Plan(Catalog(), DropCheck("ck_a"));

        Assert.DoesNotContain("ck_a", plan[0], StringComparison.Ordinal);
        Assert.Contains("CONSTRAINT ck_inl CHECK", plan[0], StringComparison.Ordinal);
        Assert.Contains("CONSTRAINT uq_b UNIQUE", plan[0], StringComparison.Ordinal);
        Assert.Contains("CONSTRAINT \"pk_t\" PRIMARY KEY", plan[0], StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the check-only drop of an inline check cuts the clause and keeps the column's other clauses")]
    public async Task Only_kind_drops_an_inline_check()
    {
        var plan = await Plan(Catalog(), DropCheck("ck_inl"));

        Assert.Contains("\"a\" integer NOT NULL", plan[0], StringComparison.Ordinal);
        Assert.DoesNotContain("ck_inl", plan[0], StringComparison.Ordinal);
        Assert.Contains("CONSTRAINT ck_a CHECK", plan[0], StringComparison.Ordinal);
    }

    [Theory(DisplayName = "the check-only drop of a name another kind carries is refused by name, with or without ifExists, pointing at DropConstraint, and nothing is planned")]
    [InlineData("pk_t", "primary key")]
    [InlineData("uq_b", "unique")]
    [InlineData("uq_inl", "unique")]
    [InlineData("fk_a", "foreign key")]
    public async Task Only_kind_refuses_another_kind(string name, string held)
    {
        foreach (var ifExists in new[] { false, true })
        {
            var refusal = await Assert.ThrowsAsync<InvalidOperationException>(() => Plan(Catalog(), DropCheck(name, ifExists)));

            Assert.Contains("has no check constraint named '" + name + "'", refusal.Message, StringComparison.Ordinal);
            Assert.Contains("DropConstraint", refusal.Message, StringComparison.Ordinal);
            Assert.Contains(held, refusal.Message, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact(DisplayName = "the check-only drop of an absent name is the rebuild's absent error, a no-op with ifExists, and an absent table is the rebuild's own error either way")]
    public async Task Only_kind_absent()
    {
        Assert.Contains("table 't' has no constraint named 'nope'", (await Assert.ThrowsAsync<InvalidOperationException>(() => Plan(Catalog(), DropCheck("nope")))).Message, StringComparison.Ordinal);
        Assert.Empty(await Plan(Catalog(), DropCheck("nope", ifExists: true)));
        foreach (var ifExists in new[] { false, true })
            Assert.Contains("does not exist", (await Assert.ThrowsAsync<InvalidOperationException>(() => Plan(Catalog(null), DropCheck("ck_a", ifExists)))).Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a hand-built AddColumn whose column carries a check is planned as a rebuild, not as a native ADD COLUMN, and the clause is in the new table text")]
    public async Task Add_column_with_a_check_is_a_rebuild()
    {
        var column = new ColumnDef("c", new TypeRef(ColumnType.Int32)) { Check = new CheckDef("ck_c", new Compare(CompareOp.Greater, new ColumnRef("c"), new IntLit(0))) };

        var plan = await Plan(Catalog(), new AddColumn("t", column));

        Assert.StartsWith("CREATE TABLE \"t__orm_rebuild\" (", plan[0], StringComparison.Ordinal);
        Assert.Contains("\"c\" integer CONSTRAINT \"ck_c\" CHECK (\"c\" > 0)", plan[0], StringComparison.Ordinal);
    }
}
