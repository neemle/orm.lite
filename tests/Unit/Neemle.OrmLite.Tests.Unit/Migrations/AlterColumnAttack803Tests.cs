using System.Data;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Sqlite;
using Neemle.OrmLite.Tests.Unit.Doubles;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// Provenance (section 803.8 / 3.3): originating review ORML-282, pass LIGHT, round 0. Each test states the property a finding
// claims is missing and FAILS on head 215d61fd, except L10 (refuted, kept as a passing guard). The failing ones are HELD
// (section 803.8): the routing items ORML-390 (L1), ORML-391 (L5, L6) and ORML-392 (L7, L8) owe the fixes; remove each Skip with its
// tests/unit-allowlist.txt line when its item lands, and the test must then pass.
public sealed class AlterColumnAttack803Tests
{
    private const string HeldL1 = "HELD (§803.8): ORML-390 owes the copy of a column whose unquoted name holds a non-letter character.";

    private const string HeldL5 = "HELD (§803.8): ORML-391 owes the refusal of a bare default that is not a plain finite number.";

    private const string HeldL6 = "HELD (§803.8): ORML-391 owes the refusal of a text default with a NUL or a lone surrogate.";

    private const string HeldL7 = "HELD (§803.8): ORML-392 owes a refusal message without the stored column text.";

    private const string HeldL8 = "HELD (§803.8): ORML-392 owes a stale-type guard that compares clauses by kind and detail.";

    private sealed record Column(string Name, string Type, bool NotNull = false, int Key = 0);

    private static RoutedCatalog Catalog(string tableSql, Column[] columns)
    {
        var catalog = new RoutedCatalog(_ => null);
        catalog.Route = text =>
        {
            if (text.Contains("table_xinfo", StringComparison.Ordinal))
                return Doubles.FakeDatabase.Rows(columns.Select((c, i) => new (string, object?)[]
                {
                    ("cid", (long)i), ("name", c.Name), ("type", c.Type), ("notnull", c.NotNull ? 1L : 0L), ("dflt_value", null),
                    ("pk", (long)c.Key), ("hidden", 0L),
                }).ToArray());
            if (!text.Contains("sqlite_schema", StringComparison.Ordinal)) return null;
            return Doubles.FakeDatabase.Rows(new[] { new (string, object?)[] { ("type", "table"), ("name", "t"), ("tbl_name", "t"), ("sql", tableSql) } });
        };
        return catalog;
    }

    private static readonly Column Id = new("id", "integer", true, 1);

    private static async Task<List<string>> Plan(RoutedCatalog catalog, Node operation)
    {
        await using var connection = catalog.Connection();
        await using var unit = await SqliteProvider.Instance.Planner.BeginUnitAsync(connection, [operation], CancellationToken.None);
        var planned = await unit.PlanAsync(operation, new RoutedCatalog.Transaction(connection), CancellationToken.None);
        return planned.Select(s => s.Text).ToList();
    }

    [Fact(Skip = HeldL7, DisplayName = "L7: a refusal of an unsegmentable stored column does not echo a stored default value")]
    public async Task L7_refusal_does_not_echo_default()
    {
        var catalog = Catalog("CREATE TABLE \"t\" (\"id\" integer NOT NULL PRIMARY KEY, \"c\" text DEFAULT 'secret-token-value' FROBNICATE)", [Id, new("c", "text")]);

        var error = await Assert.ThrowsAsync<NotSupportedException>(() => Plan(catalog, new AlterColumn("t", "c", Nullable: false)));

        Assert.DoesNotContain("secret-token-value", error.Message, StringComparison.Ordinal);
    }

    [Theory(Skip = HeldL5, DisplayName = "L5: a hand-built bare default that is not a plain finite number is refused at validation")]
    [InlineData("NaN")]
    [InlineData("Infinity")]
    [InlineData("-Infinity")]
    [InlineData("1e400")]
    public void L5_bare_default_must_be_plain_finite(string text)
    {
        var node = new AlterColumn("t", "c", Default: new BareLit(text));

        Assert.ThrowsAny<Exception>(() => DdlCompiler.Validate(node, SqliteProvider.Instance));
        Assert.ThrowsAny<Exception>(() => DdlCompiler.Validate(node, Neemle.OrmLite.Postgres.PostgresProvider.Instance));
    }

    [Theory(Skip = HeldL6, DisplayName = "L6: a hand-built text default with a NUL or a lone surrogate is refused at validation, as the typed path refuses it")]
    [InlineData("a\0b")]
    [InlineData("a\uD800")]
    public void L6_text_default_defects(string text)
    {
        var node = new AlterColumn("t", "c", Default: new StringLit(text));

        Assert.ThrowsAny<Exception>(() => DdlCompiler.Validate(node, SqliteProvider.Instance));
        Assert.ThrowsAny<Exception>(() => DdlCompiler.Validate(node, Neemle.OrmLite.Postgres.PostgresProvider.Instance));
    }

    [Fact(Skip = HeldL8, DisplayName = "L8: a stated decimal type matches a stored decimal COLLATE clause that names the collation quoted")]
    public async Task L8_quoted_collation_matches()
    {
        var catalog = Catalog(
            "CREATE TABLE \"t\" (\"id\" integer NOT NULL PRIMARY KEY, \"c\" text COLLATE \"orm_decimal\" CHECK (orm_decimal_fits(\"c\", 12, 2)))",
            [Id, new("c", "text")]);
        var change = new AlterColumn("t", "c", new TypeRef(ColumnType.Decimal, 12, 2), new TypeRef(ColumnType.Decimal, 14, 2));

        Assert.NotEmpty(await Plan(catalog, change));
    }

    [Fact(DisplayName = "L10: the members of a script that change the same column each start from what the one before left")]
    public async Task L10_script_members_are_sequential()
    {
        var catalog = Catalog("CREATE TABLE \"t\" (\"id\" integer NOT NULL PRIMARY KEY, \"c\" integer)", [Id, new("c", "integer")]);
        var script = new Script([new AlterColumn("t", "c", Nullable: false), new AlterColumn("t", "c", Default: new IntLit(1))]);

        var plan = await Plan(catalog, script);

        var creates = plan.Where(p => p.StartsWith("CREATE TABLE", StringComparison.Ordinal)).ToList();
        Assert.Equal(2, creates.Count);
        Assert.Contains("NOT NULL", creates[1], StringComparison.Ordinal);
    }

    [Fact(Skip = HeldL1, DisplayName = "L1: a column whose unquoted name holds a character the tokenizer does not call a letter is still copied by a rebuild")]
    public async Task L1_nonletter_name_is_copied()
    {
        var catalog = Catalog(
            "CREATE TABLE \"t\" (\"id\" integer NOT NULL PRIMARY KEY, price€ text, \"c\" integer)",
            [Id, new("price€", "text"), new("c", "integer")]);

        var plan = await Plan(catalog, new AlterColumn("t", "c", Nullable: false));

        Assert.Contains(plan, p => p.StartsWith("INSERT INTO", StringComparison.Ordinal) && p.Contains("price€", StringComparison.Ordinal));
    }
}
