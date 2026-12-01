using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Sqlite;
using Neemle.OrmLite.Tests.Unit.Doubles;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// ORML-421 (findings R2F1, R2F2 and the class behind ORML-394, ORML-416 and ORML-417): the one scan of everything a SQLite
// type change keeps as stored, attacked with generated columns, partial and expression indexes, views, triggers and foreign
// keys, every spelling of a name, comments and text that only look like readers, and the changes that must not be refused.
public sealed class AlterColumnReaderScanTests
{
    private const string Plain = "CREATE TABLE \"t\" (\"id\" integer NOT NULL PRIMARY KEY, \"c\" integer, \"z\" text)";

    private static RoutedCatalog Catalog(string tableSql, params (string Type, string Name, string Table, string Sql)[] more) =>
        Catalog(tableSql, [("id", "integer", true, 1, 0), ("c", "integer", false, 0, 0), ("z", "text", false, 0, 0)], more);

    private static RoutedCatalog Catalog(
        string tableSql, (string Name, string Type, bool NotNull, int Key, int Hidden)[] columns, params (string Type, string Name, string Table, string Sql)[] more)
    {
        var catalog = new RoutedCatalog(_ => null);
        catalog.Route = text =>
        {
            if (text.Contains("table_xinfo", StringComparison.Ordinal))
                return FakeDatabase.Rows(columns.Select((c, i) => new (string, object?)[]
                {
                    ("cid", (long)i), ("name", c.Name), ("type", c.Type), ("notnull", c.NotNull ? 1L : 0L), ("dflt_value", null),
                    ("pk", (long)c.Key), ("hidden", (long)c.Hidden),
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

    private static AlterColumn ToText() => new("t", "c", new TypeRef(ColumnType.Int32), new TypeRef(ColumnType.Text));

    private static Task<NotSupportedException> Refused(RoutedCatalog catalog) =>
        Assert.ThrowsAsync<NotSupportedException>(() => Plan(catalog, ToText()));

    private static string Table(string other) =>
        "CREATE TABLE \"t\" (\"id\" integer NOT NULL PRIMARY KEY, \"c\" integer, \"z\" text" + other + ")";

    [Theory(DisplayName = "a generated column of another column that reads the changed column is refused, in every spelling of the name")]
    [InlineData(", \"b\" integer GENERATED ALWAYS AS (\"c\" > 5) VIRTUAL")]
    [InlineData(", \"b\" integer GENERATED ALWAYS AS (c > 5) STORED")]
    [InlineData(", \"b\" integer AS (C * 2)")]
    [InlineData(", \"b\" integer AS ([c] + 1)")]
    [InlineData(", \"b\" integer AS (`c` + 1)")]
    [InlineData(", \"b\" integer AS (t.c + 1)")]
    [InlineData(", \"b\" integer AS (abs(z) + (c))")]
    public async Task Generated_readers(string generated)
    {
        var refusal = await Refused(Catalog(Table(generated), [("id", "integer", true, 1, 0), ("c", "integer", false, 0, 0), ("z", "text", false, 0, 0), ("b", "integer", false, 0, 2)]));

        Assert.Contains("column 'c' of table 't'", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("generated column 'b'", refusal.Message, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "an index whose predicate or key expression reads the changed column is refused; a plain key is not a reader")]
    [InlineData("CREATE UNIQUE INDEX \"ux\" ON \"t\" (\"z\") WHERE \"c\" > 5", true)]
    [InlineData("CREATE UNIQUE INDEX ux ON t (z) WHERE [c] IS NOT NULL", true)]
    [InlineData("CREATE INDEX \"ix\" ON \"t\" ((\"c\" + 1))", true)]
    [InlineData("CREATE INDEX ix ON t (z, (c * 2))", true)]
    [InlineData("CREATE INDEX ix ON t (z, abs(c))", true)]
    [InlineData("CREATE INDEX ix ON t ((c))", true)]
    [InlineData("CREATE INDEX ix ON main.t (z) WHERE `C` < 3 AND z <> 'x'", true)]
    [InlineData("CREATE INDEX ix ON t (c)", false)]
    [InlineData("CREATE INDEX ix ON t (c COLLATE NOCASE DESC, z)", false)]
    [InlineData("CREATE INDEX ix ON t (z) WHERE z IS NOT NULL", false)]
    [InlineData("CREATE INDEX ix ON t (lower(z)) WHERE length(z) > 2", false)]
    [InlineData("CREATE INDEX ix ON t (z) WHERE z = 'c' /* c */ -- c", false)]
    public async Task Index_readers(string index, bool refused)
    {
        var catalog = Catalog(Plain, ("index", "ix", "t", index));

        if (refused) Assert.Contains("the index", (await Refused(catalog)).Message, StringComparison.Ordinal);
        else Assert.NotEmpty(await Plan(catalog, ToText()));
    }

    [Theory(DisplayName = "a view or a trigger that reads the changed column, or every column of the table, is refused")]
    [InlineData("view", "v", "t", "CREATE VIEW \"v\" AS SELECT \"c\" FROM \"t\" WHERE \"c\" > 10")]
    [InlineData("view", "v", "t", "CREATE VIEW v AS SELECT * FROM t")]
    [InlineData("view", "v", "t", "CREATE VIEW v AS SELECT id, * FROM t")]
    [InlineData("view", "v", "t", "CREATE VIEW v AS SELECT x.* FROM t AS x")]
    [InlineData("view", "v", "t", "CREATE VIEW v AS SELECT a.[c] FROM t a")]
    [InlineData("view", "v", "t", "CREATE VIEW v AS SELECT id FROM t ORDER BY C")]
    [InlineData("trigger", "tr", "t", "CREATE TRIGGER tr AFTER INSERT ON t WHEN NEW.c > 5 BEGIN SELECT 1; END")]
    [InlineData("trigger", "tr", "t", "CREATE TRIGGER tr AFTER UPDATE OF c ON t BEGIN SELECT 1; END")]
    [InlineData("trigger", "tr", "t", "CREATE TRIGGER tr AFTER DELETE ON t BEGIN INSERT INTO log SELECT * FROM t; END")]
    [InlineData("trigger", "tr", "other", "CREATE TRIGGER tr AFTER INSERT ON other BEGIN UPDATE t SET z = 'x' WHERE c = NEW.id; END")]
    public async Task View_and_trigger_readers(string type, string name, string owner, string sql)
    {
        var catalog = Catalog(Plain, (type, name, owner, sql));

        var refusal = await Refused(catalog);

        Assert.Contains("column 'c' of table 't'", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("the " + type + " '" + name + "'", refusal.Message, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "a view or a trigger that does not read the changed column, or only a name that looks like it, does not block the change")]
    [InlineData("view", "v", "t", "CREATE VIEW v AS SELECT id, z FROM t")]
    [InlineData("view", "v", "t", "CREATE VIEW v AS SELECT count(*) FROM t")]
    [InlineData("view", "v", "t", "CREATE VIEW v AS SELECT c FROM other")]
    [InlineData("view", "v", "t", "CREATE VIEW v AS SELECT id FROM t WHERE z = 'c' /* c */ -- c")]
    [InlineData("trigger", "tr", "t", "CREATE TRIGGER tr AFTER INSERT ON t BEGIN SELECT 1; END")]
    [InlineData("trigger", "tr", "other", "CREATE TRIGGER tr AFTER INSERT ON other BEGIN UPDATE other SET c = 1; END")]
    public async Task Views_and_triggers_that_do_not_read(string type, string name, string owner, string sql) =>
        Assert.NotEmpty(await Plan(Catalog(Plain, (type, name, owner, sql)), ToText()));

    [Theory(DisplayName = "a foreign key that joins the changed column, from the column, from the table or from another table, is refused")]
    [InlineData("CREATE TABLE \"t\" (\"id\" integer NOT NULL PRIMARY KEY, \"c\" integer REFERENCES \"p\" (\"id\"), \"z\" text)", null)]
    [InlineData("CREATE TABLE \"t\" (\"id\" integer NOT NULL PRIMARY KEY, \"c\" integer, \"z\" text, FOREIGN KEY (\"c\") REFERENCES p (id))", null)]
    [InlineData("CREATE TABLE \"t\" (\"id\" integer NOT NULL PRIMARY KEY, \"c\" integer, \"z\" text, CONSTRAINT fk FOREIGN KEY ([C]) REFERENCES p (id))", null)]
    [InlineData(Plain, "CREATE TABLE child (id integer, p integer REFERENCES t (c))")]
    [InlineData(Plain, "CREATE TABLE child (id integer, p integer, FOREIGN KEY (p) REFERENCES main.\"t\" (\"c\"))")]
    [InlineData(Plain, "CREATE TABLE t2 (id integer, p integer REFERENCES t (c) ON DELETE CASCADE)")]
    public async Task Foreign_key_readers(string tableSql, string? child)
    {
        var catalog = child is null ? Catalog(tableSql) : Catalog(tableSql, ("table", "child", "child", child));

        Assert.Contains("foreign key", (await Refused(catalog)).Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a foreign key to another column of the table, or to another table, does not block the change")]
    public async Task Foreign_keys_that_do_not_join_the_column() =>
        Assert.NotEmpty(await Plan(
            Catalog(Plain, ("table", "child", "child", "CREATE TABLE child (id integer, p integer REFERENCES t (id), q integer REFERENCES other (c))")),
            ToText()));

    [Theory(DisplayName = "a type change that plans nothing is never refused: the same storage class reads the same values")]
    [InlineData("CREATE VIEW v AS SELECT * FROM t")]
    [InlineData("CREATE UNIQUE INDEX ux ON t (z) WHERE c > 5")]
    public async Task Empty_plans_are_not_refused(string reader)
    {
        var catalog = Catalog(Table(", CHECK (c > 5), \"b\" integer AS (c + 1)"), ("view", "v", "t", reader));
        var widen = new AlterColumn("t", "c", new TypeRef(ColumnType.Int32), new TypeRef(ColumnType.Int64));

        Assert.Empty(await Plan(catalog, widen));
    }

    [Fact(DisplayName = "a uuid made text plans nothing and is not refused by a reader of the column")]
    public async Task Uuid_to_text_is_not_refused()
    {
        var catalog = Catalog("CREATE TABLE \"t\" (\"id\" integer NOT NULL PRIMARY KEY, \"c\" text, \"z\" text, CHECK (c <> ''))", [("id", "integer", true, 1, 0), ("c", "text", false, 0, 0), ("z", "text", false, 0, 0)]);

        Assert.Empty(await Plan(catalog, new AlterColumn("t", "c", new TypeRef(ColumnType.Uuid), new TypeRef(ColumnType.Text))));
    }

    [Fact(DisplayName = "a change that is not a type change keeps every reader as stored and plans its rebuild")]
    public async Task Other_changes_are_not_refused()
    {
        var catalog = Catalog(Table(", CHECK (c > 5), \"b\" integer AS (c + 1)"), ("view", "v", "t", "CREATE VIEW v AS SELECT * FROM t"));

        Assert.NotEmpty(await Plan(catalog, new AlterColumn("t", "c", Nullable: false)));
    }

    [Fact(DisplayName = "the stated type is still checked first, and the rule of the column's own is refused when the type is rewritten")]
    public async Task Own_rule_and_stale_type()
    {
        var own = Catalog("CREATE TABLE \"t\" (\"id\" integer NOT NULL PRIMARY KEY, \"c\" integer CHECK (\"c\" > 3), \"z\" text)");
        await Assert.ThrowsAsync<NotSupportedException>(() => Plan(own, ToText()));
        Assert.Empty(await Plan(own, new AlterColumn("t", "c", new TypeRef(ColumnType.Int32), new TypeRef(ColumnType.Int64))));

        var stale = new AlterColumn("t", "c", new TypeRef(ColumnType.Text), new TypeRef(ColumnType.Uuid));
        await Assert.ThrowsAnyAsync<Exception>(() => Plan(Catalog(Plain, ("view", "v", "t", "CREATE VIEW v AS SELECT c FROM t")), stale));
    }

    [Fact(DisplayName = "a column whose name is a function name is not read by a call of that function, and is read by its use as a column")]
    public async Task Function_names_are_not_columns()
    {
        var table = "CREATE TABLE \"t\" (\"id\" integer NOT NULL PRIMARY KEY, \"length\" integer, \"z\" text, CHECK (length(z) > 3))";
        var columns = new[] { ("id", "integer", true, 1, 0), ("length", "integer", false, 0, 0), ("z", "text", false, 0, 0) };
        var change = new AlterColumn("t", "length", new TypeRef(ColumnType.Int32), new TypeRef(ColumnType.Text));

        Assert.NotEmpty(await Plan(Catalog(table, columns), change));
        Assert.NotEmpty(await Plan(Catalog(table.Replace("CHECK (length(z) > 3)", "CHECK (z <> 'length' /* length */)", StringComparison.Ordinal), columns), change));
        await Assert.ThrowsAsync<NotSupportedException>(() => Plan(Catalog(table.Replace("length(z) > 3", "length(z) > length", StringComparison.Ordinal), columns), change));
    }

    [Fact(DisplayName = "a table without a row id keeps its tail and is scanned the same way")]
    public async Task Without_rowid()
    {
        var catalog = Catalog("CREATE TABLE \"t\" (\"id\" integer NOT NULL PRIMARY KEY, \"c\" integer, \"z\" text, CHECK (c > 5)) WITHOUT ROWID");

        await Refused(catalog);
    }

    [Theory(DisplayName = "stored SQL that cannot be read is refused, and no refusal repeats stored text")]
    [InlineData("index", "ix", "t", "CREATE INDEX ix 'secret-token'")]
    [InlineData("index", "ix", "t", "CREATE INDEX ix ON t (z 'secret-token'")]
    [InlineData("view", "v", "t", "")]
    [InlineData("trigger", "tr", "t", "   ")]
    public async Task Unreadable_text_fails_closed(string type, string name, string owner, string sql)
    {
        var refusal = await Refused(Catalog(Plain, (type, name, owner, sql)));

        Assert.Contains("column 'c' of table 't'", refusal.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("secret-token", refusal.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "no refusal repeats a default value, a rule or a view body")]
    public async Task No_stored_text_in_a_refusal()
    {
        var catalog = Catalog(
            "CREATE TABLE \"t\" (\"id\" integer NOT NULL PRIMARY KEY, \"c\" integer, \"z\" text DEFAULT 'secret-token', \"b\" integer AS (c + 7731))",
            [("id", "integer", true, 1, 0), ("c", "integer", false, 0, 0), ("z", "text", false, 0, 0), ("b", "integer", false, 0, 2)],
            ("view", "v", "t", "CREATE VIEW v AS SELECT c, 'secret-view' FROM t"));

        var refusal = await Refused(catalog);

        Assert.DoesNotContain("secret", refusal.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("7731", refusal.Message, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "a column whose name holds a character Unicode does not call a letter is found by every reader, as SQLite reads the name")]
    [InlineData(", CHECK (c\u20ac > 5)")]
    [InlineData(", \"b\" integer AS (c\u20ac + 1)")]
    [InlineData(", CHECK (\"c\u20ac\" > 5)")]
    public async Task Non_letter_names_are_found(string reader)
    {
        var table = "CREATE TABLE \"t\" (\"id\" integer NOT NULL PRIMARY KEY, \"c\u20ac\" integer, \"z\" text" + reader + ")";
        var catalog = Catalog(table, [("id", "integer", true, 1, 0), ("c\u20ac", "integer", false, 0, 0), ("z", "text", false, 0, 0)]);

        await Assert.ThrowsAsync<NotSupportedException>(() => Plan(catalog, new AlterColumn("t", "c\u20ac", new TypeRef(ColumnType.Int32), new TypeRef(ColumnType.Text))));
    }

    [Fact(DisplayName = "a no-break space is part of a name for SQLite, so it does not end the name of the column that a rule reads")]
    public async Task Non_ascii_space_is_part_of_a_name()
    {
        var catalog = Catalog(Table(", CHECK (c\u00A0> 5)"));

        Assert.NotEmpty(await Plan(catalog, ToText()));
    }

    [Theory(DisplayName = "a view or a trigger over the table that holds the word NATURAL is refused, because a NATURAL join reads every column of the same name without spelling it")]
    [InlineData("view", "v", "t", "CREATE VIEW v AS SELECT t.id FROM t NATURAL JOIN u")]
    [InlineData("view", "v", "t", "CREATE VIEW v AS SELECT a.id FROM t AS a natural left join u")]
    [InlineData("view", "v", "t", "CREATE VIEW \"v\" AS SELECT 1 FROM main.\"t\" NATURAL INNER JOIN u")]
    [InlineData("trigger", "tr", "other", "CREATE TRIGGER tr AFTER INSERT ON other BEGIN INSERT INTO log SELECT 1 FROM t NATURAL JOIN other; END")]
    [InlineData("trigger", "tr", "t", "CREATE TRIGGER tr AFTER INSERT ON t BEGIN INSERT INTO log SELECT 1 FROM u NATURAL JOIN w; END")]
    public async Task Natural_readers(string type, string name, string owner, string sql)
    {
        var refusal = await Refused(Catalog(Plain, (type, name, owner, sql)));

        Assert.Contains("column 'c' of table 't'", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("the " + type + " '" + name + "'", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("NATURAL", refusal.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the refusal of a NATURAL join names the object and repeats no stored text")]
    public async Task Natural_refusal_repeats_no_stored_text()
    {
        var refusal = await Refused(Catalog(Plain, ("view", "v", "t", "CREATE VIEW v AS SELECT 'secret-token' FROM t NATURAL JOIN u")));

        Assert.Contains("the view 'v'", refusal.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("secret-token", refusal.Message, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "a view or a trigger that does not name the table is let go before the word NATURAL is looked for, and a view that names the table without NATURAL follows the existing rule")]
    [InlineData("view", "v", "t", "CREATE VIEW v AS SELECT u.id FROM u NATURAL JOIN w")]
    [InlineData("view", "v", "t", "CREATE VIEW v AS SELECT t.id FROM t JOIN u USING (id)")]
    [InlineData("view", "v", "t", "CREATE VIEW v AS SELECT id FROM t WHERE z = 'natural' /* natural */ -- natural")]
    [InlineData("trigger", "tr", "other", "CREATE TRIGGER tr AFTER INSERT ON other BEGIN INSERT INTO log SELECT 1 FROM u NATURAL JOIN w; END")]
    public async Task Natural_controls(string type, string name, string owner, string sql) =>
        Assert.NotEmpty(await Plan(Catalog(Plain, (type, name, owner, sql)), ToText()));

    [Fact(DisplayName = "a view that selects every column of a view over the table is refused through the inner view")]
    public async Task View_over_a_view()
    {
        var refusal = await Refused(Catalog(Plain, ("view", "v1", "t", "CREATE VIEW v1 AS SELECT * FROM t"), ("view", "v2", "v2", "CREATE VIEW v2 AS SELECT * FROM v1")));

        Assert.Contains("the view 'v1'", refusal.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "an Int32 made Int64 is planned, not refused, when a NATURAL view of the table exists, since no stored type is rewritten")]
    public async Task Widening_with_a_natural_view_is_planned()
    {
        var catalog = Catalog(Plain, ("view", "v", "t", "CREATE VIEW v AS SELECT t.id FROM t NATURAL JOIN u"));

        Assert.Empty(await Plan(catalog, new AlterColumn("t", "c", new TypeRef(ColumnType.Int32), new TypeRef(ColumnType.Int64))));
        Assert.NotEmpty(await Plan(catalog, new AlterColumn("t", "c", new TypeRef(ColumnType.Int32), new TypeRef(ColumnType.Int64), Nullable: false)));
    }

    [Fact(DisplayName = "an Int32 made Int64 with a new NOT NULL and a new default is planned, not refused, with a view, a CHECK rule and an index that read the column")]
    public async Task Widening_with_readers_present_is_planned()
    {
        var catalog = Catalog(
            Table(", CHECK (c > 5), \"b\" integer AS (c + 1)"),
            ("view", "v", "t", "CREATE VIEW v AS SELECT c FROM t"),
            ("index", "ix", "t", "CREATE INDEX ix ON t (z) WHERE c > 5"));
        var change = new AlterColumn("t", "c", new TypeRef(ColumnType.Int32), new TypeRef(ColumnType.Int64), Default: new IntLit(0), Nullable: false);

        Assert.NotEmpty(await Plan(catalog, change));
    }

    [Fact(DisplayName = "a no-break space at the start of a name is a name character: a rule that reads the name with it is a reader of that column and not of the column without it")]
    public async Task Leading_non_ascii_space_is_part_of_a_name()
    {
        var spaced = "CREATE TABLE \"t\" (\"id\" integer NOT NULL PRIMARY KEY, \"\u00A0c\" integer, \"c\" integer, \"z\" text, CHECK (\u00A0c > 5))";
        var columns = new[] { ("id", "integer", true, 1, 0), ("\u00A0c", "integer", false, 0, 0), ("c", "integer", false, 0, 0), ("z", "text", false, 0, 0) };

        await Assert.ThrowsAsync<NotSupportedException>(() => Plan(Catalog(spaced, columns), new AlterColumn("t", "\u00A0c", new TypeRef(ColumnType.Int32), new TypeRef(ColumnType.Text))));
        Assert.NotEmpty(await Plan(Catalog(spaced, columns), new AlterColumn("t", "c", new TypeRef(ColumnType.Int32), new TypeRef(ColumnType.Text))));
    }

    [Fact(DisplayName = "the tokenizer keeps a no-break space at the start of a word as part of the word, and ends a word at an ASCII space")]
    public void Tokenizer_leading_non_ascii_space()
    {
        var tokens = SqliteSqlText.Tokenize("\u00A0c d");

        Assert.Equal(["\u00A0c", "d"], tokens.Select(t => t.Value));
        Assert.All(tokens, t => Assert.Equal(SqlTokenKind.Word, t.Kind));
    }
}
