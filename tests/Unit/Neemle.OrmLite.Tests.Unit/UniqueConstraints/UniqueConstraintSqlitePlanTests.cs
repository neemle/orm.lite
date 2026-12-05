using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Sqlite;
using Neemle.OrmLite.Tests.Unit.Doubles;

namespace Neemle.OrmLite.Tests.Unit.UniqueConstraints;

// ORML-286 on the Unit tier, SQLite side: the plan of AddConstraint (plain and guarded) and of the kind-checked
// DropConstraint against a scripted catalogue (what the catalogue says is the stored text of the table). The table is
// rebuilt on a real database in the Integration tier; here the statement list the planner returns is the subject.
public sealed class UniqueConstraintSqlitePlanTests
{
    private const string Stored =
        "CREATE TABLE \"t\" (\"id\" integer NOT NULL, \"a\" integer CONSTRAINT inline_nn NOT NULL, \"b\" integer CONSTRAINT uq_inl UNIQUE, "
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

    private static AddConstraint Add(string name = "uq_new", bool guarded = false, params string[] columns) =>
        new("t", new UniqueDef(name, DdlColumns(columns.Length == 0 ? ["b", "a"] : columns))) { IfNotExists = guarded };

    private static NodeList DdlColumns(IEnumerable<string> names) => NodeList.Of(names.Select(n => (Node)new ColumnRef(n)));

    [Fact(DisplayName = "a plain add is one rebuild whose CREATE TABLE keeps every stored definition and ends with the new UNIQUE definition, columns in the order written")]
    public async Task Plain_add_appends_the_definition()
    {
        var plan = await Plan(Catalog(), Add());

        Assert.StartsWith("CREATE TABLE \"t__orm_rebuild\" (", plan[0], StringComparison.Ordinal);
        Assert.EndsWith("CONSTRAINT \"Fk_A\" FOREIGN KEY (\"a\") REFERENCES \"p\" (\"id\"), CONSTRAINT \"uq_new\" UNIQUE (\"b\", \"a\"))", plan[0], StringComparison.Ordinal);
        Assert.Contains(plan, text => text.StartsWith("INSERT INTO \"t__orm_rebuild\"", StringComparison.Ordinal));
        Assert.Contains("DROP TABLE IF EXISTS \"t\"", plan);
    }

    [Theory(DisplayName = "a guarded add whose name the table carries, of any kind, plans nothing and rebuilds nothing, as SQLite compares names")]
    [InlineData("pk_t")]
    [InlineData("uq_b")]
    [InlineData("UQ_B")]
    [InlineData("ck_a")]
    [InlineData("fk_a")]
    [InlineData("uq_inl")]
    public async Task Guarded_add_present(string name) => Assert.Empty(await Plan(Catalog(), Add(name, guarded: true)));

    [Fact(DisplayName = "a guarded add whose name is absent is the same rebuild as the plain add, and a name that only a NOT NULL clause carries is no constraint")]
    public async Task Guarded_add_absent()
    {
        Assert.Equal(await Plan(Catalog(), Add()), await Plan(Catalog(), Add(guarded: true)));
        Assert.NotEmpty(await Plan(Catalog(), Add("inline_nn", guarded: true)));
    }

    [Theory(DisplayName = "a plain add of a name the table already carries (any kind, table level or inline, any ASCII case) is refused and plans nothing")]
    [InlineData("uq_b")]
    [InlineData("PK_T")]
    [InlineData("ck_a")]
    [InlineData("fk_a")]
    [InlineData("uq_inl")]
    public async Task Plain_add_refused_on_a_present_name(string name)
    {
        var refusal = await Assert.ThrowsAsync<InvalidOperationException>(() => Plan(Catalog(), Add(name)));

        Assert.Contains("already has a constraint named", refusal.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "an absent table is the rebuild's own error, plain or guarded, and the name comparison is the ASCII fold: e-acute and E-acute are two names")]
    public async Task Absent_table_and_non_ascii_names()
    {
        foreach (var guarded in new[] { false, true })
            Assert.Contains("table 't' does not exist", (await Assert.ThrowsAsync<InvalidOperationException>(() => Plan(Catalog(null), Add(guarded: guarded)))).Message, StringComparison.Ordinal);
        var stored = "CREATE TABLE \"t\" (\"id\" integer, \"a\" integer, \"b\" integer, "
            + "CONSTRAINT \"é\" UNIQUE (\"b\"))";

        Assert.Empty(await Plan(Catalog(stored), Add("é", guarded: true)));
        Assert.NotEmpty(await Plan(Catalog(stored), Add("É", guarded: true)));
        Assert.Contains("CONSTRAINT \"É\" UNIQUE", (await Plan(Catalog(stored), Add("É")))[0], StringComparison.Ordinal);
    }

    private static DropConstraint DropUnique(string name, bool ifExists = false) =>
        new("t", name, ifExists) { OnlyKind = CatalogConstraintKind.Unique };

    [Fact(DisplayName = "the kind-checked drop of a table-level unique constraint is one rebuild that lacks exactly that definition")]
    public async Task Only_kind_drops_a_table_level_constraint()
    {
        var plan = await Plan(Catalog(), DropUnique("uq_b"));

        Assert.DoesNotContain("uq_b", plan[0], StringComparison.Ordinal);
        Assert.Contains("CONSTRAINT ck_a CHECK", plan[0], StringComparison.Ordinal);
        Assert.Contains("CONSTRAINT \"pk_t\" PRIMARY KEY", plan[0], StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the kind-checked drop of an inline unique clause cuts the clause and keeps the column's other clauses")]
    public async Task Only_kind_drops_an_inline_constraint()
    {
        var stored = "CREATE TABLE \"t\" (\"id\" integer, \"a\" integer, \"b\" text CONSTRAINT uq_inl UNIQUE NOT NULL)";

        var plan = await Plan(Catalog(stored), DropUnique("uq_inl"));

        Assert.Contains("\"b\" text NOT NULL)", plan[0], StringComparison.Ordinal);
        Assert.DoesNotContain("UNIQUE", plan[0], StringComparison.Ordinal);
    }

    [Theory(DisplayName = "the kind-checked drop of a name another kind carries is refused by name, with or without ifExists, pointing at DropConstraint, and nothing is planned")]
    [InlineData("pk_t", "primary key")]
    [InlineData("ck_a", "check")]
    [InlineData("fk_a", "foreign key")]
    public async Task Only_kind_refuses_another_kind(string name, string held)
    {
        foreach (var ifExists in new[] { false, true })
        {
            var refusal = await Assert.ThrowsAsync<InvalidOperationException>(() => Plan(Catalog(), DropUnique(name, ifExists)));

            Assert.Contains("has no unique constraint named '" + name + "'", refusal.Message, StringComparison.Ordinal);
            Assert.Contains("DropConstraint", refusal.Message, StringComparison.Ordinal);
            Assert.Contains(held, refusal.Message, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact(DisplayName = "the kind-checked drop of an absent name is the rebuild's absent error, a no-op with ifExists, and an absent table is the rebuild's own error either way")]
    public async Task Only_kind_absent()
    {
        Assert.Contains("table 't' has no constraint named 'nope'", (await Assert.ThrowsAsync<InvalidOperationException>(() => Plan(Catalog(), DropUnique("nope")))).Message, StringComparison.Ordinal);
        Assert.Empty(await Plan(Catalog(), DropUnique("nope", ifExists: true)));
        foreach (var ifExists in new[] { false, true })
            Assert.Contains("does not exist", (await Assert.ThrowsAsync<InvalidOperationException>(() => Plan(Catalog(null), DropUnique("uq_b", ifExists)))).Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "DropForeignKey keeps its refusal words for a name another kind carries and adds the pointer to DropConstraint, and DropConstraint without a kind still drops any kind")]
    public async Task Drop_foreign_key_and_any_kind_unchanged()
    {
        var refusal = await Assert.ThrowsAsync<InvalidOperationException>(() => Plan(Catalog(), new DropForeignKey("uq_b", "t")));

        Assert.Contains("no foreign key constraint named 'uq_b'", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("DropConstraint", refusal.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("uq_b", (await Plan(Catalog(), new DropConstraint("t", "uq_b", false)))[0], StringComparison.Ordinal);
        Assert.DoesNotContain("ck_a", (await Plan(Catalog(), new DropConstraint("t", "ck_a", false)))[0], StringComparison.Ordinal);
    }
}
