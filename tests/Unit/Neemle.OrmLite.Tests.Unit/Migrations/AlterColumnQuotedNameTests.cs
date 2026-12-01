using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Sqlite;
using Neemle.OrmLite.Tests.Unit.Doubles;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// ORML-436 (section 802 finding on ORML-282): SQLite takes a single-quoted string wherever a plain name is expected, so a
// view, trigger, index or foreign key that spells the column or the table that way reads the column all the same. The reader
// scan lets a text literal count as a possible name, which can only refuse more; these tests pin every spelling of the
// finding, the controls that must still be planned, and the over-refusal that is accepted and documented.
public sealed class AlterColumnQuotedNameTests
{
    private const string Plain = "CREATE TABLE \"t\" (\"id\" integer NOT NULL PRIMARY KEY, \"a\" integer, \"b\" text)";

    private static RoutedCatalog Catalog(string tableSql, params (string Type, string Name, string Table, string Sql)[] more)
    {
        var catalog = new RoutedCatalog(_ => null);
        catalog.Route = text =>
        {
            if (text.Contains("table_xinfo", StringComparison.Ordinal))
                return FakeDatabase.Rows(new[] { ("id", "integer", 1L), ("a", "integer", 0L), ("b", "text", 0L) }.Select((c, i) => new (string, object?)[]
                {
                    ("cid", (long)i), ("name", c.Item1), ("type", c.Item2), ("notnull", c.Item3), ("dflt_value", null), ("pk", c.Item3), ("hidden", 0L),
                }).ToArray());
            if (!text.Contains("sqlite_schema", StringComparison.Ordinal)) return null;
            var rows = new List<(string Type, string Name, string Table, string Sql)> { ("table", "t", "t", tableSql) };
            rows.AddRange(more);
            return FakeDatabase.Rows(rows.Select(r => new (string, object?)[]
                { ("type", r.Type), ("name", r.Name), ("tbl_name", r.Table), ("sql", r.Sql) }).ToArray());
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

    private static AlterColumn ToText() => new("t", "a", new TypeRef(ColumnType.Int32), new TypeRef(ColumnType.Text));

    private static Task<NotSupportedException> Refused(RoutedCatalog catalog) =>
        Assert.ThrowsAsync<NotSupportedException>(() => Plan(catalog, ToText()));

    [Theory(DisplayName = "a view, a trigger or an index that spells the column or the table with single quotes is refused, as the plain spelling is")]
    [InlineData("view", "v", "t", "CREATE VIEW v AS SELECT id FROM t WHERE t.'a' > 3")]
    [InlineData("view", "v", "t", "CREATE VIEW v AS SELECT t.id FROM t JOIN u USING ('a')")]
    [InlineData("view", "v", "t", "CREATE VIEW v AS SELECT a FROM 't'")]
    [InlineData("view", "v", "t", "CREATE VIEW v AS SELECT a FROM main.'t'")]
    [InlineData("view", "v", "t", "CREATE VIEW v AS SELECT x.'a' FROM t AS x")]
    [InlineData("view", "v", "t", "CREATE VIEW v AS SELECT id FROM t ORDER BY 'a'")]
    [InlineData("trigger", "tr", "t", "CREATE TRIGGER tr AFTER INSERT ON t BEGIN INSERT INTO log VALUES (new.'a'); END")]
    [InlineData("trigger", "tr", "t", "CREATE TRIGGER tr AFTER UPDATE OF 'a' ON t BEGIN SELECT 1; END")]
    [InlineData("trigger", "tr", "other", "CREATE TRIGGER tr AFTER INSERT ON other BEGIN INSERT INTO log SELECT a FROM 't'; END")]
    [InlineData("trigger", "tr", "other", "CREATE TRIGGER tr AFTER INSERT ON other BEGIN UPDATE t SET b = 'x' WHERE t.'a' = new.id; END")]
    [InlineData("index", "ix", "t", "CREATE INDEX ix ON t (b) WHERE t.'a' > 1")]
    [InlineData("index", "ix", "t", "CREATE INDEX ix ON t (b) WHERE 'a' > 1")]
    public async Task Single_quoted_readers_are_refused(string type, string name, string owner, string sql)
    {
        var refusal = await Refused(Catalog(Plain, (type, name, owner, sql)));

        Assert.Contains("column 'a' of table 't'", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("the " + type + " '" + name + "'", refusal.Message, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "a foreign key that spells the column or the table with single quotes is refused, from the table or from another table")]
    [InlineData("CREATE TABLE \"t\" (\"id\" integer NOT NULL PRIMARY KEY, \"a\" integer, \"b\" text, FOREIGN KEY ('a') REFERENCES other (id))", null)]
    [InlineData("CREATE TABLE \"t\" (\"id\" integer NOT NULL PRIMARY KEY, \"a\" integer, \"b\" text, CONSTRAINT fk FOREIGN KEY ('a') REFERENCES other (id))", null)]
    [InlineData("CREATE TABLE \"t\" (\"id\" integer NOT NULL PRIMARY KEY, \"a\" integer, \"b\" text, CHECK (t.'a' > 1))", null)]
    [InlineData(Plain, "CREATE TABLE child (id integer, x integer REFERENCES t ('a'))")]
    [InlineData(Plain, "CREATE TABLE child (id integer, x integer REFERENCES 't' (a))")]
    [InlineData(Plain, "CREATE TABLE child (id integer, x integer, FOREIGN KEY (x) REFERENCES t ('a'))")]
    [InlineData(Plain, "CREATE TABLE child (id integer, x integer, FOREIGN KEY (x) REFERENCES main.'t' ('a'))")]
    public async Task Single_quoted_foreign_keys_are_refused(string tableSql, string? child)
    {
        var catalog = child is null ? Catalog(tableSql) : Catalog(tableSql, ("table", "child", "child", child));

        var refusal = await Refused(catalog);

        Assert.Contains("column 'a' of table 't'", refusal.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the refusal of a single-quoted reader names the object and repeats no stored text")]
    public async Task Single_quoted_refusal_repeats_no_stored_text()
    {
        var refusal = await Refused(Catalog(Plain, ("view", "v", "t", "CREATE VIEW v AS SELECT 'secret-token' FROM t WHERE t.'a' > 3")));

        Assert.Contains("the view 'v'", refusal.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("secret-token", refusal.Message, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "a text literal that is not in a name position is allowed to over-refuse: a literal equal to the column name counts as a name")]
    [InlineData("view", "v", "t", "CREATE VIEW v AS SELECT id FROM t WHERE b = 'a'")]
    [InlineData("trigger", "tr", "t", "CREATE TRIGGER tr AFTER INSERT ON t WHEN new.b = 'a' BEGIN SELECT 1; END")]
    [InlineData("index", "ix", "t", "CREATE INDEX ix ON t (b) WHERE b = 'a'")]
    public async Task A_literal_equal_to_the_column_over_refuses(string type, string name, string owner, string sql) =>
        Assert.Contains("the " + type + " '" + name + "'", (await Refused(Catalog(Plain, (type, name, owner, sql)))).Message, StringComparison.Ordinal);

    [Theory(DisplayName = "a text literal that does not equal the column or the table, or that sits in an object that does not name the table, does not block the change")]
    [InlineData("view", "v", "t", "CREATE VIEW v AS SELECT id FROM t WHERE b = 'ab'")]
    [InlineData("view", "v", "t", "CREATE VIEW v AS SELECT id FROM t WHERE b = 'a b' /* 'a' */ -- 'a'")]
    [InlineData("view", "v", "t", "CREATE VIEW v AS SELECT id, 'x' FROM t WHERE b = 'zzz'")]
    [InlineData("view", "v", "t", "CREATE VIEW v AS SELECT 'a' FROM u")]
    [InlineData("view", "v", "t", "CREATE VIEW v AS SELECT x FROM 'u' WHERE y = 'a'")]
    [InlineData("trigger", "tr", "other", "CREATE TRIGGER tr AFTER INSERT ON other BEGIN INSERT INTO log VALUES ('a'); END")]
    [InlineData("trigger", "tr", "t", "CREATE TRIGGER tr AFTER INSERT ON t BEGIN INSERT INTO log VALUES (new.id, 'zzz'); END")]
    [InlineData("index", "ix", "t", "CREATE INDEX ix ON t (b) WHERE b = 'ab'")]
    [InlineData("table", "child", "child", "CREATE TABLE child (id integer, x integer REFERENCES t ('id'), y integer REFERENCES 'other' ('a'))")]
    public async Task Other_literals_do_not_block(string type, string name, string owner, string sql) =>
        Assert.NotEmpty(await Plan(Catalog(Plain, (type, name, owner, sql)), ToText()));

    [Fact(DisplayName = "a column made wider plans nothing, and a nullability change is planned, under a single-quoted reader")]
    public async Task Changes_that_keep_the_stored_type_are_planned()
    {
        var catalog = Catalog(Plain, ("view", "v", "t", "CREATE VIEW v AS SELECT id FROM t WHERE t.'a' > 3"));

        Assert.Empty(await Plan(catalog, new AlterColumn("t", "a", new TypeRef(ColumnType.Int32), new TypeRef(ColumnType.Int64))));
        Assert.NotEmpty(await Plan(catalog, new AlterColumn("t", "a", Nullable: false)));
    }

    [Fact(DisplayName = "the tokenizer keeps a single-quoted string a literal: it may name, a name token does, a symbol never does")]
    public void Tokens_that_may_name()
    {
        var tokens = SqliteSqlText.Tokenize("'a' a \"a\" [a] (");

        Assert.Equal([SqlTokenKind.Literal, SqlTokenKind.Word, SqlTokenKind.Identifier, SqlTokenKind.Identifier, SqlTokenKind.Symbol], tokens.Select(t => t.Kind));
        Assert.Equal([false, true, true, true, false], tokens.Select(t => t.Names("A")));
        Assert.Equal([true, true, true, true, false], tokens.Select(t => t.MayName("A")));
        Assert.False(tokens[0].MayName("b"));
    }
}
