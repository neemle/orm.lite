using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.ColumnExpressions;

// ORML-280 U2 on the Unit tier: the text each provider writes for every shape. Literals are typed, a name is one quoted
// identifier, and hostile text is one quoted literal. No engine runs here; the Integration tier runs the same shapes.
public sealed class ColumnExpressionRenderingTests
{
    private static string Pg(ColumnPredicate predicate) => PostgresProvider.Instance.CreateSerializer().Fragment(predicate.ToNode());

    private static string Lite(ColumnPredicate predicate) => SqliteProvider.Instance.CreateSerializer().Fragment(predicate.ToNode());

    private static string Pg(ColumnValue value) => PostgresProvider.Instance.CreateSerializer().Fragment(value.ToNode());

    private static string Lite(ColumnValue value) => SqliteProvider.Instance.CreateSerializer().Fragment(value.ToNode());

    private static readonly ColumnValue A = ColumnValue.Column("a");

    private static ColumnPredicate P(long n) => ColumnPredicate.Equal(A, ColumnValue.Integer(n));

    public static TheoryData<string, ColumnPredicate, string> Shared() => new()
    {
        { "text", ColumnPredicate.Equal(A, ColumnValue.Text("x")), "\"a\" = 'x'" },
        { "a quote in text is doubled", ColumnPredicate.Equal(A, ColumnValue.Text("it's")), "\"a\" = 'it''s'" },
        { "integer", ColumnPredicate.Less(A, ColumnValue.Integer(-7)), "\"a\" < -7" },
        { "bool", ColumnPredicate.Equal(A, ColumnValue.Bool(true)), "\"a\" = true" },
        { "not equal", ColumnPredicate.NotEqual(A, ColumnValue.Integer(1)), "\"a\" <> 1" },
        { "less or equal", ColumnPredicate.LessOrEqual(A, ColumnValue.Integer(1)), "\"a\" <= 1" },
        { "greater", ColumnPredicate.Greater(A, ColumnValue.Integer(1)), "\"a\" > 1" },
        { "greater or equal", ColumnPredicate.GreaterOrEqual(A, ColumnValue.Integer(1)), "\"a\" >= 1" },
        { "column against column", ColumnPredicate.Less(A, ColumnValue.Column("b")), "\"a\" < \"b\"" },
        { "is null", ColumnPredicate.IsNull(A), "\"a\" IS NULL" },
        { "is not null", ColumnPredicate.IsNotNull(A), "\"a\" IS NOT NULL" },
        { "in", ColumnPredicate.In(A, ColumnValue.Integer(1), ColumnValue.Integer(2)), "\"a\" IN (1, 2)" },
        { "and of three is parenthesised from the left", ColumnPredicate.And(P(1), P(2), P(3)), "((\"a\" = 1 AND \"a\" = 2) AND \"a\" = 3)" },
        { "or of three is parenthesised from the left", ColumnPredicate.Or(P(1), P(2), P(3)), "((\"a\" = 1 OR \"a\" = 2) OR \"a\" = 3)" },
        { "not keeps its operand in parentheses", ColumnPredicate.Not(P(1)), "NOT (\"a\" = 1)" },
        { "not over or", !(P(1) | P(2)), "NOT ((\"a\" = 1 OR \"a\" = 2))" },
        { "or under and", (P(1) | P(2)) & P(3), "((\"a\" = 1 OR \"a\" = 2) AND \"a\" = 3)" },
        { "always", ColumnPredicate.Always(), "true" },
        { "lower", ColumnPredicate.Equal(ColumnValue.Lower(A), ColumnValue.Text("x")), "lower(\"a\") = 'x'" },
        { "length", ColumnPredicate.Greater(ColumnValue.Length(A), ColumnValue.Integer(3)), "length(\"a\") > 3" },
        { "coalesce", ColumnPredicate.Equal(ColumnValue.Coalesce(A, ColumnValue.Column("b"), ColumnValue.Text("")), ColumnValue.Text("x")), "coalesce(\"a\", \"b\", '') = 'x'" },
        { "uuid", ColumnPredicate.Equal(A, ColumnValue.Uuid(Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e"))), "\"a\" = '0f8fad5b-d9cb-469f-a165-70867728950e'" },
        { "timestamp", ColumnPredicate.Less(A, ColumnValue.Timestamp(new DateTime(2024, 5, 6, 7, 8, 9, DateTimeKind.Utc))), "\"a\" < '2024-05-06T07:08:09.0000000Z'" },
        { "a name with a quote is one quoted name", ColumnPredicate.IsNull(ColumnValue.Column("we\"ird")), "\"we\"\"ird\" IS NULL" },
        { "hostile text is one quoted literal", ColumnPredicate.Equal(A, ColumnValue.Text("'; DROP TABLE t; --")), "\"a\" = '''; DROP TABLE t; --'" },
        { "a hostile name is one quoted name", ColumnPredicate.IsNull(ColumnValue.Column("a\"; DROP TABLE t; --")), "\"a\"\"; DROP TABLE t; --\" IS NULL" },
    };

    [Theory(DisplayName = "ORML-280 AC2 both providers write the same text for the shapes the dialects do not spell differently")]
    [MemberData(nameof(Shared))]
    public void Shared_shapes(string what, ColumnPredicate predicate, string expected)
    {
        Assert.Equal(expected, Pg(predicate));
        // ORML-353 (D2): SQLite writes a flag as 1 or 0, the two rows that hold one.
        var lite = what is "bool" or "always" ? expected.Replace("true", "1", StringComparison.Ordinal) : expected;
        Assert.Equal(lite, Lite(predicate));
        Assert.True(what.Length > 0);
    }

    [Fact(DisplayName = "ORML-280 AC2 a decimal is an unquoted number on PostgreSQL and its exact quoted text on SQLite, with its scale kept")]
    public void Decimal_rendering()
    {
        var nine = ColumnPredicate.Less(A, ColumnValue.Decimal(9.50m));
        var negative = ColumnPredicate.Greater(A, ColumnValue.Decimal(-0.005m));
        var whole = ColumnPredicate.Equal(A, ColumnValue.Decimal(10m));

        Assert.Equal("\"a\" < 9.50", Pg(nine));
        Assert.Equal("CAST(\"a\" AS text) COLLATE orm_decimal < '9.50'", Lite(nine));
        Assert.Equal("\"a\" > -0.005", Pg(negative));
        Assert.Equal("CAST(\"a\" AS text) COLLATE orm_decimal > '-0.005'", Lite(negative));
        Assert.Equal("\"a\" = 10", Pg(whole));
        Assert.Equal("CAST(\"a\" AS text) COLLATE orm_decimal = '10'", Lite(whole));
        Assert.Equal("79228162514264337593543950335", Pg(ColumnValue.Decimal(decimal.MaxValue)));
    }

    [Fact(DisplayName = "ORML-280 AC2 on SQLite a comparison that carries a decimal literal is written over the text of both sides under the decimal collation, whatever the other side is; PostgreSQL writes it plainly")]
    public void Sqlite_decimal_comparisons_are_numeric_whatever_the_other_side_is()
    {
        var literalOnTheLeft = ColumnPredicate.Less(ColumnValue.Decimal(9.5m), A);
        var function = ColumnPredicate.Greater(ColumnValue.Length(A), ColumnValue.Decimal(9.5m));
        var coalesced = ColumnPredicate.Equal(ColumnValue.Coalesce(A, ColumnValue.Decimal(0m)), ColumnValue.Integer(5));
        var inList = ColumnPredicate.In(ColumnValue.Length(A), ColumnValue.Decimal(5m), ColumnValue.Decimal(2.5m));
        var mixed = ColumnPredicate.In(A, ColumnValue.Decimal(1m), ColumnValue.Column("b"));
        var onTheListSide = ColumnPredicate.In(ColumnValue.Integer(3), A, ColumnValue.Decimal(1m));

        Assert.Equal("'9.5' COLLATE orm_decimal < CAST(\"a\" AS text)", Lite(literalOnTheLeft));
        Assert.Equal("CAST(length(\"a\") AS text) COLLATE orm_decimal > '9.5'", Lite(function));
        Assert.Equal("CAST(coalesce(\"a\", '0') AS text) COLLATE orm_decimal = CAST(5 AS text)", Lite(coalesced));
        Assert.Equal("CAST(length(\"a\") AS text) COLLATE orm_decimal IN ('5', '2.5')", Lite(inList));
        Assert.Equal("CAST(\"a\" AS text) COLLATE orm_decimal IN ('1', CAST(\"b\" AS text))", Lite(mixed));
        Assert.Equal("CAST(3 AS text) COLLATE orm_decimal IN (CAST(\"a\" AS text), '1')", Lite(onTheListSide));

        // F-12: the decimal is carried by the term alone, and two calls deep.
        var onlyTheTerm = ColumnPredicate.In(ColumnValue.Decimal(1m), A, ColumnValue.Column("b"));
        var twoDeep = ColumnPredicate.Greater(ColumnValue.Length(ColumnValue.Coalesce(A, ColumnValue.Decimal(1.5m))), ColumnValue.Integer(2));
        var threeDeep = ColumnPredicate.Equal(ColumnValue.Lower(ColumnValue.Length(ColumnValue.Coalesce(ColumnValue.Column("b"), ColumnValue.Decimal(2m)))), ColumnValue.Integer(1));
        Assert.Equal("'1' COLLATE orm_decimal IN (CAST(\"a\" AS text), CAST(\"b\" AS text))", Lite(onlyTheTerm));
        Assert.Equal("CAST(length(coalesce(\"a\", '1.5')) AS text) COLLATE orm_decimal > CAST(2 AS text)", Lite(twoDeep));
        Assert.Equal("CAST(lower(length(coalesce(\"b\", '2'))) AS text) COLLATE orm_decimal = CAST(1 AS text)", Lite(threeDeep));
        Assert.Equal("1 IN (\"a\", \"b\")", Pg(onlyTheTerm));
        Assert.Equal("length(coalesce(\"a\", 1.5)) > 2", Pg(twoDeep));
        Assert.Equal("9.5 < \"a\"", Pg(literalOnTheLeft));
        Assert.Equal("length(\"a\") > 9.5", Pg(function));
        Assert.Equal("coalesce(\"a\", 0) = 5", Pg(coalesced));
        Assert.Equal("length(\"a\") IN (5, 2.5)", Pg(inList));
    }

    [Fact(DisplayName = "ORML-280 F-A on SQLite a JSON number compared with a decimal literal is the text of the member (null when it is no number), not a double; against another literal it is still the number read")]
    public void Sqlite_json_number_against_a_decimal_is_the_member_text()
    {
        var number = ColumnValue.JsonKeyValue("doc", new JsonKey("n"), JsonValueOrder.Number);
        var exact = ColumnPredicate.Equal(number, ColumnValue.Decimal(9007199254740993m));
        var onTheRight = ColumnPredicate.Less(ColumnValue.Decimal(1.5m), number);
        var inList = ColumnPredicate.In(number, ColumnValue.Decimal(1m), ColumnValue.Decimal(2m));
        var text = ColumnPredicate.Equal(ColumnValue.JsonKeyValue("doc", new JsonKey("n")), ColumnValue.Decimal(1m));
        var flag = ColumnPredicate.Equal(ColumnValue.JsonKeyValue("doc", new JsonKey("n"), JsonValueOrder.Boolean), ColumnValue.Decimal(1m));
        var plain = ColumnPredicate.Greater(number, ColumnValue.Integer(5));
        const string Member = "orm_json_text(\"doc\", 'n')";
        const string Read = "CAST(orm_json_number_text(" + Member + ") AS text)";

        Assert.Equal(Read + " COLLATE orm_decimal = '9007199254740993'", Lite(exact));
        Assert.Equal("'1.5' COLLATE orm_decimal < " + Read, Lite(onTheRight));
        Assert.Equal(Read + " COLLATE orm_decimal IN ('1', '2')", Lite(inList));
        Assert.Equal("CAST(" + Member + " AS text) COLLATE orm_decimal = '1'", Lite(text));
        Assert.Equal("CAST(orm_json_boolean(" + Member + ") AS text) COLLATE orm_decimal = '1'", Lite(flag));
        Assert.Equal("orm_json_number(" + Member + ") > 5", Lite(plain));
        Assert.Equal(
            "CAST(coalesce(orm_json_number_text(" + Member + "), '0') AS text) COLLATE orm_decimal = '9007199254740993'",
            Lite(ColumnPredicate.Equal(ColumnValue.Coalesce(number, ColumnValue.Decimal(0m)), ColumnValue.Decimal(9007199254740993m))));
        Assert.Equal("(CASE WHEN pg_input_is_valid((\"doc\" ->> 'n'), 'numeric') THEN (\"doc\" ->> 'n') END)::numeric = 9007199254740993", Pg(exact));
    }

    [Fact(DisplayName = "ORML-280 AC2 a comparison that carries no decimal literal is written as before on SQLite")]
    public void Sqlite_comparisons_without_a_decimal_are_plain()
    {
        Assert.Equal("length(\"a\") > 3", Lite(ColumnPredicate.Greater(ColumnValue.Length(A), ColumnValue.Integer(3))));
        Assert.Equal("\"a\" IN (1, 2)", Lite(ColumnPredicate.In(A, ColumnValue.Integer(1), ColumnValue.Integer(2))));
    }

    [Fact(DisplayName = "ORML-280 AC2 the decimal text is invariant of the thread's culture")]
    public void Decimal_text_is_culture_free()
    {
        var before = Thread.CurrentThread.CurrentCulture;
        try
        {
            var comma = (System.Globalization.CultureInfo)System.Globalization.CultureInfo.InvariantCulture.Clone();
            comma.NumberFormat.NumberDecimalSeparator = ",";
            Thread.CurrentThread.CurrentCulture = comma;
            Assert.Equal("9,50", 9.50m.ToString(System.Globalization.CultureInfo.CurrentCulture));
            Assert.Equal("9.50", Pg(ColumnValue.Decimal(9.50m)));
            Assert.Equal("'9.50'", Lite(ColumnValue.Decimal(9.50m)));
            Assert.Equal("CAST(\"a\" AS text) COLLATE orm_decimal < '9.50'", Lite(ColumnPredicate.Less(A, ColumnValue.Decimal(9.50m))));
        }
        finally
        {
            Thread.CurrentThread.CurrentCulture = before;
        }
    }

    [Fact(DisplayName = "ORML-280 AC2 the provider's current moment is its own function on each provider")]
    public void Now_rendering()
    {
        Assert.Equal("now()", Pg(ColumnValue.Now()));
        Assert.StartsWith("(strftime(", Lite(ColumnValue.Now()), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "ORML-280 AC2 a JSON key is read as a quoted literal key, in the order it is compared in, on each provider")]
    public void Json_key_rendering()
    {
        var text = ColumnValue.JsonKeyValue("doc", new JsonKey("k"));
        var number = ColumnValue.JsonKeyValue("doc", new JsonKey("k"), JsonValueOrder.Number);
        var flag = ColumnValue.JsonKeyValue("doc", new JsonKey("k"), JsonValueOrder.Boolean);

        Assert.Equal("(\"doc\" ->> 'k')", Pg(text));
        Assert.Equal("(CASE WHEN pg_input_is_valid((\"doc\" ->> 'k'), 'numeric') THEN (\"doc\" ->> 'k') END)::numeric", Pg(number));
        Assert.Equal("(CASE WHEN pg_input_is_valid((\"doc\" ->> 'k'), 'boolean') THEN (\"doc\" ->> 'k') END)::boolean", Pg(flag));
        Assert.Equal(Lite(ColumnValue.JsonKeyValue("doc", new JsonKey("k"), JsonValueOrder.Text)), Lite(text));
        Assert.NotEqual(Lite(text), Lite(number));
        Assert.NotEqual(Lite(text), Lite(flag));
        Assert.NotEqual(Lite(number), Lite(flag));
    }

    [Fact(DisplayName = "ORML-280 AC2 a hostile JSON key is one quoted literal, never syntax")]
    public void Hostile_key_is_a_literal()
    {
        var hostile = ColumnValue.JsonKeyValue("doc", new JsonKey("k') OR ('1'='1"));

        Assert.Equal("(\"doc\" ->> 'k'') OR (''1''=''1')", Pg(hostile));
        Assert.Contains("'k'') OR (''1''=''1'", Lite(hostile), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "ORML-280 AC2 a backslash in text stays one literal on both providers")]
    public void Backslash_text()
    {
        var predicate = ColumnPredicate.Equal(A, ColumnValue.Text("a\\'; DROP TABLE t; --"));

        var pg = Pg(predicate);
        var lite = Lite(predicate);

        Assert.StartsWith("\"a\" = ", pg, StringComparison.Ordinal);
        Assert.Contains("DROP TABLE t; --", pg, StringComparison.Ordinal);
        Assert.Equal("\"a\" = 'a\\''; DROP TABLE t; --'", lite);
    }

    [Fact(DisplayName = "ORML-280 AC2 the length function is spelled length")]
    public void Length_is_spelled()
    {
        Assert.Equal("length(\"a\")", Pg(ColumnValue.Length(A)));
        Assert.Equal("length(\"a\")", Lite(ColumnValue.Length(A)));
    }
}
