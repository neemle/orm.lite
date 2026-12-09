using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// ORML-282, the SQLite column-text splitter, built and gated on its own (checkpoint C3). Two oracles that do not derive
// from the splitter alone: the differential one (for a column the library's own serializer writes, every facet edit must
// reproduce what the serializer writes for the altered definition) and the hard-coded one (literal expected strings for
// the forms a host can write by hand through Raw). The real-engine oracle is the Integration tier's.
public sealed class SqliteColumnTextTests
{
    private static readonly ISqlProvider Sqlite = SqliteProvider.Instance;

    private static string Serialize(ColumnDef column) => Sqlite.CreateSerializer().Fragment(column);

    private static string Edit(string column, AlterColumn change)
    {
        var table = SqliteSqlText.ParseTable("CREATE TABLE \"t\" (" + column + ", \"other\" text)");
        return SqliteColumnText.Edit(table.Definitions[0], change, SqliteProvider.Instance, "column 'a' of table 't'");
    }

    private static AlterColumn NotNull(bool nullable) => new("t", "a", Nullable: nullable);

    private static AlterColumn Default(Node value) => new("t", "a", Default: value);

    private static readonly AlterColumn NoDefault = new("t", "a", DropDefault: true);

    // The literal oracle: a stored column text, the change, the text that must come out. Written by hand from the SQLite
    // grammar, never taken from the splitter.
    public static TheoryData<string, int, string> Literal => new()
    {
        { "\"a\" integer", 0, "\"a\" integer NOT NULL" },
        { "\"a\" integer NOT NULL", 0, "\"a\" integer NOT NULL" },
        { "\"a\" integer NULL", 0, "\"a\" integer NOT NULL" },
        { "\"a\" integer NOT NULL ON CONFLICT FAIL", 1, "\"a\" integer" },
        { "\"a\" integer CONSTRAINT nn NOT NULL DEFAULT 0", 1, "\"a\" integer DEFAULT 0" },
        { "\"a\" integer NOT NULL DEFAULT 5", 2, "\"a\" integer NOT NULL DEFAULT 7" },
        { "\"a\" integer NOT NULL DEFAULT -5", 3, "\"a\" integer NOT NULL" },
        { "\"a\" real DEFAULT 1.5 UNIQUE", 2, "\"a\" real UNIQUE DEFAULT 7" },
        { "\"a\" real DEFAULT 1E-05", 3, "\"a\" real" },
        { "\"a\" real DEFAULT -1.5E+3 NOT NULL", 1, "\"a\" real DEFAULT -1.5E+3" },
        { "\"a\" real DEFAULT .5 NOT NULL", 1, "\"a\" real DEFAULT .5" },
        { "\"a\" integer DEFAULT 0x1F NOT NULL", 1, "\"a\" integer DEFAULT 0x1F" },
        { "\"a\" text DEFAULT 'NOT NULL'", 0, "\"a\" text NOT NULL DEFAULT 'NOT NULL'" },
        { "\"a\" text DEFAULT x'0a'", 0, "\"a\" text NOT NULL DEFAULT x'0a'" },
        { "\"a\" text DEFAULT (strftime('%Y', 'now') || 'x') NOT NULL", 1, "\"a\" text DEFAULT (strftime('%Y', 'now') || 'x')" },
        { "\"default\" integer", 0, "\"default\" integer NOT NULL" },
        { "\"a\" varchar(20) NOT NULL", 1, "\"a\" varchar(20)" },
        { "\"a\" numeric(10, 2) CHECK (\"a\" > 0)", 0, "\"a\" numeric(10, 2) CHECK (\"a\" > 0) NOT NULL" },
        { "\"a\" text COLLATE nocase UNIQUE", 2, "\"a\" text COLLATE nocase UNIQUE DEFAULT 7" },
        { "\"a\" integer REFERENCES \"p\" (\"id\") ON DELETE CASCADE NOT NULL", 1, "\"a\" integer REFERENCES \"p\" (\"id\") ON DELETE CASCADE" },
        { "\"a\" integer REFERENCES \"p\" NOT DEFERRABLE INITIALLY DEFERRED NOT NULL", 1, "\"a\" integer REFERENCES \"p\" NOT DEFERRABLE INITIALLY DEFERRED" },
        { "\"a\" text CONSTRAINT d DEFAULT 'x'", 3, "\"a\" text" },
        { "\"check\" integer NOT NULL", 1, "\"check\" integer" },
        { "\"a\" \"default\" NOT NULL", 1, "\"a\" \"default\"" },
        { "\"a\" 'not null' NOT NULL", 1, "\"a\" 'not null'" },
        { "\"a\" integer UNIQUE DEFAULT 1", 0, "\"a\" integer UNIQUE NOT NULL DEFAULT 1" },
        { "a integer", 0, "a integer NOT NULL" },
        { "\"a\"", 0, "\"a\" NOT NULL" },
    };

    private static AlterColumn Change(int which) => which switch
    {
        0 => NotNull(false),
        1 => NotNull(true),
        2 => Default(new IntLit(7)),
        _ => NoDefault,
    };

    [Theory(DisplayName = "hard-coded oracle: a stored column text edited for one facet gives the text written out by hand, every other clause kept")]
    [MemberData(nameof(Literal))]
    public void Literal_forms(string stored, int change, string expected) =>
        Assert.Equal(expected, Edit(stored, Change(change)));

    [Fact(DisplayName = "a change that alters nothing returns the stored text byte for byte, spacing and case included")]
    public void No_change_keeps_the_bytes()
    {
        const string stored = "\"a\"   INTEGER\n  NOT NULL   default 0";

        Assert.Equal(stored, Edit(stored, NotNull(false)));
        Assert.Equal("\"a\"   integer", Edit("\"a\"   integer", new AlterColumn("t", "a", new TypeRef(ColumnType.Int32), new TypeRef(ColumnType.Int64))));
        Assert.Equal("\"a\" INTEGER", Edit("\"a\" INTEGER", new AlterColumn("t", "a", new TypeRef(ColumnType.Int32), new TypeRef(ColumnType.Int64))));
        Assert.Equal("\"a\" text", Edit("\"a\" text", new AlterColumn("t", "a", new TypeRef(ColumnType.Uuid), new TypeRef(ColumnType.Text))));
    }

    [Fact(DisplayName = "an Int32 column made decimal gets the type and the two decimal clauses right after it, and keeps its rule and default")]
    public void Integer_to_decimal()
    {
        var change = new AlterColumn("t", "a", new TypeRef(ColumnType.Int32), new TypeRef(ColumnType.Decimal, 12, 2));

        Assert.Equal(
            "\"a\" text COLLATE orm_decimal CHECK (orm_decimal_fits(\"a\", 12, 2)) NOT NULL DEFAULT 0",
            Edit("\"a\" integer NOT NULL DEFAULT 0", change));
    }

    [Fact(DisplayName = "a decimal scale widening rewrites the arguments of the decimal check in place and nothing else")]
    public void Decimal_widening()
    {
        var change = new AlterColumn("t", "a", new TypeRef(ColumnType.Decimal, 12, 2), new TypeRef(ColumnType.Decimal, 14, 3));

        Assert.Equal(
            "\"a\" text COLLATE orm_decimal CHECK (orm_decimal_fits(\"a\", 14, 3)) UNIQUE NOT NULL",
            Edit("\"a\" text COLLATE orm_decimal CHECK (orm_decimal_fits(\"a\", 12, 2)) UNIQUE NOT NULL", change));
    }

    [Fact(DisplayName = "a default-only change of a decimal column keeps its collation and its check")]
    public void Decimal_default_change_keeps_the_clauses()
    {
        Assert.Equal(
            "\"a\" text COLLATE orm_decimal CHECK (orm_decimal_fits(\"a\", 12, 2)) DEFAULT 7",
            Edit("\"a\" text COLLATE orm_decimal CHECK (orm_decimal_fits(\"a\", 12, 2)) DEFAULT 0", Default(new IntLit(7))));
    }

    [Theory(DisplayName = "a stored column the allow-list does not cover is refused by name, without the stored text, never guessed")]
    [InlineData("\"a\" integer NOT NULL FOO", "FOO")]
    [InlineData("\"a\" integer DEFAULT", "DEFAULT")]
    [InlineData("\"a\" integer DEFAULT +", "sign")]
    [InlineData("\"a\" integer DEFAULT *", "does not start")]
    [InlineData("\"a\" integer CHECK a > 0", "CHECK")]
    [InlineData("\"a\" integer CONSTRAINT n", "CONSTRAINT")]
    [InlineData("\"a\" integer COLLATE", "COLLATE")]
    [InlineData("\"a\" integer REFERENCES", "REFERENCES")]
    [InlineData("\"a\" integer REFERENCES p ON DELETE SET FOO", "referential")]
    [InlineData("\"a\" integer GENERATED x", "GENERATED")]
    [InlineData("\"a\" integer AS 1", "parenthesised")]
    public void Unknown_text_is_refused(string stored, string reason)
    {
        var refusal = Assert.Throws<NotSupportedException>(() => Edit(stored, NotNull(false)));

        Assert.Contains(reason, refusal.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(stored, refusal.Message, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "a refusal never repeats a stored literal or a stored type, in any clause position")]
    [InlineData("\"a\" integer DEFAULT 1 'SECRET-TOKEN-123'")]
    [InlineData("\"a\" integer DEFAULT 1 \"SECRET-TOKEN-123\"")]
    [InlineData("\"a\" integer DEFAULT -'SECRET-TOKEN-123'")]
    [InlineData("\"a\" integer DEFAULT 'SECRET-TOKEN-123' FOO")]
    public void Refusal_does_not_echo_stored_values(string stored)
    {
        var refusal = Assert.Throws<NotSupportedException>(() => Edit(stored, NotNull(false)));

        Assert.DoesNotContain("SECRET-TOKEN-123", refusal.Message, StringComparison.Ordinal);
        Assert.Contains("column 'a' of table 't'", refusal.Message, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "an equivalent stored form of a decimal column is not a stale type: quoted or cased names, a CONSTRAINT prefix, spacing, clause order")]
    [InlineData("\"a\" text COLLATE \"orm_decimal\" CHECK (orm_decimal_fits(\"a\", 12, 2))")]
    [InlineData("\"a\" TEXT collate ORM_DECIMAL check (ORM_DECIMAL_FITS(\"a\",12,2))")]
    [InlineData("\"a\" text CONSTRAINT c1 COLLATE orm_decimal CONSTRAINT c2 CHECK (  orm_decimal_fits( \"a\" , 12 ,   2 ) )")]
    [InlineData("\"a\" text CHECK (orm_decimal_fits(\"a\", 12, 2)) COLLATE orm_decimal")]
    [InlineData("\"A\" text COLLATE orm_decimal CHECK (orm_decimal_fits(a, 12, 2))")]
    public void Equivalent_decimal_clauses_pass_the_guard(string stored)
    {
        var change = new AlterColumn("t", "a", new TypeRef(ColumnType.Decimal, 12, 2), new TypeRef(ColumnType.Decimal, 14, 2));

        Assert.Contains("14, 2", Edit(stored, change), StringComparison.Ordinal);
    }

    private static string CheckDetail(string body)
    {
        var table = SqliteSqlText.ParseTable("CREATE TABLE \"t\" (\"a\" text CHECK (" + body + "), \"other\" text)");
        return SqliteColumnText.Split(table.Definitions[0], "column 'a' of table 't'").Clauses.Single(c => c.Kind == ColumnClauseKind.Check).Detail;
    }

    // The guard stands before a destructive rewrite, so the Detail of a CHECK must tell two different bodies apart:
    // the encoding of a token is injective, each pair below is two bodies that mean different things.
    [Theory(DisplayName = "two CHECK bodies that differ only in how a literal holds a space, a backslash or a following word have different details")]
    [InlineData("a = 'a\\_b'", "a = 'a b'")]
    [InlineData("a = 'a\\' x", "a = 'a' x")]
    [InlineData("a = 'a\\' x", "a = 'a x'")]
    public void Literal_escapes_keep_the_details_apart(string left, string right)
    {
        Assert.NotEqual(CheckDetail(left), CheckDetail(right));
    }

    [Theory(DisplayName = "two CHECK bodies that differ only in a quoted name against a symbol or a literal have different details")]
    [InlineData("\"+\"", "+")]
    [InlineData("\"S:+\"", "+")]
    [InlineData("a = \"L:a\"", "a = 'a'")]
    [InlineData("a = \"a\"", "a = 'a'")]
    public void Token_kinds_keep_the_details_apart(string left, string right)
    {
        Assert.NotEqual(CheckDetail(left), CheckDetail(right));
    }

    [Fact(DisplayName = "a literal that holds the name of the decimal function is a text, not the function: the rule stays a rule of its own")]
    public void Literal_with_the_function_name_is_not_a_decimal_rule()
    {
        var change = new AlterColumn("t", "a", new TypeRef(ColumnType.Int32), new TypeRef(ColumnType.Text));

        var refusal = Assert.Throws<NotSupportedException>(() => Edit("\"a\" integer CHECK (\"a\" <> 'x orm_decimal_fits')", change));

        Assert.Contains("CHECK", refusal.Message, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "a decimal column that differs in its rules is still a stale type, and the message does not print the stored text")]
    [InlineData("\"a\" text COLLATE orm_decimal CHECK (orm_decimal_fits(\"a\", 12, 3))")]
    [InlineData("\"a\" text COLLATE orm_decimal CHECK (orm_decimal_fits(\"a\", 13, 2))")]
    [InlineData("\"a\" text CHECK (orm_decimal_fits(\"a\", 12, 2))")]
    [InlineData("\"a\" text COLLATE orm_decimal")]
    [InlineData("\"a\" text COLLATE orm_decimal CHECK (orm_decimal_fits(\"a\", 12, 2) AND a > 0)")]
    [InlineData("\"a\" text COLLATE orm_decimal COLLATE orm_decimal CHECK (orm_decimal_fits(\"a\", 12, 2))")]
    [InlineData("\"a\" SECRETTYPENAME456")]
    [InlineData("\"a\" text COLLATE orm_decimal CHECK (orm_decimal_fits(\"b\", 12, 2))")]
    [InlineData("\"a\" text COLLATE orm_decimal CHECK (orm_decimal_fits('a', 12, 2))")]
    [InlineData("\"a\" text COLLATE orm_decimal CHECK (orm_decimal_fits(\"a\", 12, -2))")]
    [InlineData("\"a\" text COLLATE orm_decimal CHECK (orm_decimal_fits(\"a\", 12.2))")]
    [InlineData("\"a\" text COLLATE orm_decimal CHECK (orm_decimal_fits(\"a\", 12, 2) > \"other\")")]
    [InlineData("\"a\" text COLLATE orm_decimal CHECK (orm_decimal_fits(\"a\", 12, 2) || 'x')")]
    public void Different_decimal_clauses_are_stale(string stored)
    {
        var change = new AlterColumn("t", "a", new TypeRef(ColumnType.Decimal, 12, 2), new TypeRef(ColumnType.Decimal, 14, 2));

        var refusal = Assert.Throws<InvalidOperationException>(() => Edit(stored, change));

        Assert.Contains("not the Decimal(12, 2)", refusal.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("SECRETTYPENAME456", refusal.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("12, 3", refusal.Message, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "a generated column is refused, with or without the GENERATED word")]
    [InlineData("\"a\" integer GENERATED ALWAYS AS (1) STORED")]
    [InlineData("\"a\" integer AS (1) VIRTUAL")]
    public void Generated_is_refused(string stored)
    {
        var refusal = Assert.Throws<NotSupportedException>(() => Edit(stored, NotNull(false)));

        Assert.Contains("generated", refusal.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "the stated current type is checked against the stored declaration and the decimal clauses")]
    public void Stale_from_is_refused()
    {
        var wrongType = new AlterColumn("t", "a", new TypeRef(ColumnType.Int32), new TypeRef(ColumnType.Int64));
        var wrongDecimal = new AlterColumn("t", "a", new TypeRef(ColumnType.Decimal, 12, 2), new TypeRef(ColumnType.Decimal, 14, 2));
        var plainText = new AlterColumn("t", "a", new TypeRef(ColumnType.Decimal, 12, 2), new TypeRef(ColumnType.Decimal, 14, 2));

        Assert.Contains("not the Int32", Assert.Throws<InvalidOperationException>(() => Edit("\"a\" text", wrongType)).Message, StringComparison.Ordinal);
        Assert.Contains("not the Decimal(12, 2)", Assert.Throws<InvalidOperationException>(
            () => Edit("\"a\" text COLLATE orm_decimal CHECK (orm_decimal_fits(\"a\", 10, 2))", wrongDecimal)).Message, StringComparison.Ordinal);
        Assert.Contains("not the Decimal(12, 2)", Assert.Throws<InvalidOperationException>(() => Edit("\"a\" text", plainText)).Message, StringComparison.Ordinal);
    }

    // The differential oracle: the library's own writer is the reference.
    private static IEnumerable<TypeRef> Types =>
    [
        new(ColumnType.Uuid), new(ColumnType.Text), new(ColumnType.Int32), new(ColumnType.Int64), new(ColumnType.Bool),
        new(ColumnType.Double), new(ColumnType.Timestamp), new(ColumnType.Date), new(ColumnType.Json),
        new(ColumnType.Decimal), new(ColumnType.Decimal, 12, 2), new(ColumnType.Decimal, 28, 0),
    ];

    private static IEnumerable<Node?> Defaults =>
    [
        null, new StringLit("x"), new StringLit("it's NOT NULL (1)"), new IntLit(5), new IntLit(-5), new BoolLit(true), new ClockNow(),
        new Cast(new StringLit("{}"), CastType.Json), new BareLit("1.5", true), new BareLit("1E-05"), new BareLit("-2.5E+3"),
    ];

    [Fact(DisplayName = "differential oracle: every facet edit of a column the serializer wrote equals the serializer's text for the altered definition")]
    public void Facet_edits_equal_the_serializer()
    {
        var checkedCases = 0;
        foreach (var type in Types)
            foreach (var nullable in new[] { true, false })
                foreach (var value in Defaults)
                {
                    var column = new ColumnDef("c", type, nullable, false, value);
                    var stored = Serialize(column);
                    var other = new IntLit(9);

                    Assert.Equal(Serialize(column with { Nullable = false }), Edit(stored, new AlterColumn("t", "c", Nullable: false)));
                    Assert.Equal(Serialize(column with { Nullable = true }), Edit(stored, new AlterColumn("t", "c", Nullable: true)));
                    Assert.Equal(Serialize(column with { Default = null }), Edit(stored, new AlterColumn("t", "c", DropDefault: true)));
                    foreach (var replacement in Defaults.OfType<Node>())
                        Assert.Equal(Serialize(column with { Default = replacement }), Edit(stored, new AlterColumn("t", "c", Default: replacement)));
                    Assert.Equal(Serialize(column with { Default = other }), Edit(stored, new AlterColumn("t", "c", Default: other)));
                    checkedCases++;
                }

        Assert.Equal(Types.Count() * 2 * Defaults.Count(), checkedCases);
    }

    private static IEnumerable<(TypeRef From, TypeRef To)> Pairs =>
    [
        (new(ColumnType.Int32), new(ColumnType.Int64)), (new(ColumnType.Int32), new(ColumnType.Double)),
        (new(ColumnType.Int32), new(ColumnType.Decimal)), (new(ColumnType.Int32), new(ColumnType.Decimal, 10, 2)),
        (new(ColumnType.Int32), new(ColumnType.Text)), (new(ColumnType.Int64), new(ColumnType.Decimal, 20, 0)),
        (new(ColumnType.Int64), new(ColumnType.Text)), (new(ColumnType.Uuid), new(ColumnType.Text)),
        (new(ColumnType.Decimal, 12, 2), new(ColumnType.Decimal, 14, 2)), (new(ColumnType.Decimal, 12, 2), new(ColumnType.Decimal, 12, 4)),
        (new(ColumnType.Decimal, 12, 2), new(ColumnType.Decimal)), (new(ColumnType.Decimal), new(ColumnType.Decimal)),
        (new(ColumnType.Decimal, 12, 2), new(ColumnType.Decimal, 6, 2)),
    ];

    [Fact(DisplayName = "differential oracle: every accepted type change equals the serializer's text for the altered definition, with each rule and default kept")]
    public void Type_edits_equal_the_serializer()
    {
        foreach (var (from, to) in Pairs.Where(p => p.From != p.To))
            foreach (var nullable in new[] { true, false })
                foreach (var value in Defaults)
                {
                    var stored = Serialize(new ColumnDef("c", from, nullable, false, value));
                    var expected = Serialize(new ColumnDef("c", to, nullable, false, value));

                    Assert.Equal(expected, Edit(stored, new AlterColumn("t", "c", from, to)));
                }
    }

    [Fact(DisplayName = "differential oracle: a type change together with a default and a rule equals the serializer's text, and applying it twice changes nothing")]
    public void Combined_edit_is_complete_and_idempotent()
    {
        foreach (var (from, to) in Pairs.Where(p => p.From != p.To))
        {
            var stored = Serialize(new ColumnDef("c", from, true, false, new IntLit(1)));
            var change = new AlterColumn("t", "c", from, to, new StringLit("d"), false, false);
            var expected = Serialize(new ColumnDef("c", to, false, false, new StringLit("d")));

            var once = Edit(stored, change);

            Assert.Equal(expected, once);
            Assert.Equal(once, Edit(once, new AlterColumn("t", "c", Default: new StringLit("d"), Nullable: false)));
        }
    }
}
