using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Neemle.OrmLite.Tests.Unit.Doubles;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// ORML-412 S1.5 on the Unit tier (no engine runs): SQLite gives CAST(x AS text) text affinity and a user function's result none,
// and an index over the function serves a comparison only when the comparand has none either, so the SQLite serializer writes a
// unary plus before the text cast of a comparison with a JSON member read, on whichever side the cast stands and for every
// comparison operator. Every other comparison is the base text, and PostgreSQL is untouched.
public sealed class SqliteMovedFieldCompareTests
{
    private sealed class Setting
    {
        public Guid Id { get; set; }

        public Jsonb? Prefs { get; set; }
    }

    static SqliteMovedFieldCompareTests() =>
        OrmMeta.Register<Setting>(EntityDescriptor.Of("Setting", "mf_unit_settings", true)
            .Property("Id", "id", ColumnType.Uuid, false, true)
            .Property("Prefs", "prefs", ColumnType.Json, true, false));

    private static readonly Node Read = new JsonKeyText(new ColumnRef("meta"), new StringLit("k"));

    private static readonly Node TextCast = new Cast(new Param(0, "x"), CastType.Text);

    private const string ReadText = "orm_json_text(\"meta\", 'k')";

    // The spelling of each operator is written here, not taken from the serializer under test.
    public static TheoryData<CompareOp, string> Ops() => new()
    {
        { CompareOp.Equal, "=" },
        { CompareOp.NotEqual, "<>" },
        { CompareOp.Less, "<" },
        { CompareOp.LessOrEqual, "<=" },
        { CompareOp.Greater, ">" },
        { CompareOp.GreaterOrEqual, ">=" },
    };

    [Fact(DisplayName = "S1.5 the roster of operators above is every CompareOp")]
    public void The_operator_table_is_complete() =>
        Assert.Equal(Enum.GetValues<CompareOp>().Order(), Ops().Select(r => (CompareOp)r[0]).Order());

    private static string Sqlite(Node node) => SqliteProvider.Instance.CreateSerializer().Serialize(node).Text;

    [Theory(DisplayName = "S1.5 a JSON member read compared with a text cast puts a unary plus before the cast, for each operator")]
    [MemberData(nameof(Ops))]
    public void Plus_after_the_operator(CompareOp op, string spelling) =>
        Assert.Equal($"{ReadText} {spelling} +CAST(@p0 AS text)", Sqlite(new Compare(op, Read, TextCast)));

    [Theory(DisplayName = "S1.5 the plus goes before whichever side is the cast")]
    [MemberData(nameof(Ops))]
    public void Plus_before_the_left_cast(CompareOp op, string spelling) =>
        Assert.Equal($"+CAST(@p0 AS text) {spelling} {ReadText}", Sqlite(new Compare(op, TextCast, Read)));

    [Fact(DisplayName = "S1.5 a bool or decimal value is turned into its text and still gets the plus")]
    public void A_converted_parameter_gets_the_plus()
    {
        Assert.Equal(
            $"{ReadText} = +CAST(@p0 AS text)", Sqlite(new Compare(CompareOp.Equal, Read, new Cast(new Param(0, true), CastType.Text))));
        Assert.Equal(
            $"{ReadText} = +CAST(@p0 AS text)", Sqlite(new Compare(CompareOp.Equal, Read, new Cast(new Param(0, 1.5m), CastType.Text))));
    }

    [Fact(DisplayName = "S1.5 every other comparison is the text it was: a plain column, a bare parameter, a typed cast, two columns")]
    public void Other_comparisons_are_unchanged()
    {
        Assert.Equal("\"c\" = CAST(@p0 AS text)", Sqlite(new Compare(CompareOp.Equal, new ColumnRef("c"), TextCast)));
        Assert.Equal("CAST(@p0 AS text) = \"c\"", Sqlite(new Compare(CompareOp.Equal, TextCast, new ColumnRef("c"))));
        Assert.Equal($"{ReadText} = @p0", Sqlite(new Compare(CompareOp.Equal, Read, new Param(0, "x"))));
        Assert.Equal(
            $"{ReadText} = CAST(@p0 AS real)", Sqlite(new Compare(CompareOp.Equal, Read, new Cast(new Param(0, 1.5), CastType.Double))));
        Assert.Equal("\"a\" = \"b\"", Sqlite(new Compare(CompareOp.Equal, new ColumnRef("a"), new ColumnRef("b"))));
        Assert.Equal(
            "CAST(@p0 AS text) = CAST(@p1 AS text)",
            Sqlite(new Compare(CompareOp.Equal, TextCast, new Cast(new Param(1, "y"), CastType.Text))));
        Assert.Equal(
            $"{ReadText} = {ReadText}", Sqlite(new Compare(CompareOp.Equal, Read, Read)));
    }

    private static Query<Setting> QueryOn(ISqlProvider provider) =>
        new(new OrmContext(new FakeDatabase().Source(), provider), _ => new Setting());

    [Fact(DisplayName = "S1.5 end to end: the translator's read is = +CAST(@p0 AS text) on SQLite and = CAST(@p0 AS text) on PostgreSQL")]
    public void The_translators_read_by_provider()
    {
        var key = new MovedFieldKey("theme");

        var sqlite = QueryOn(SqliteProvider.Instance).Where(s => Db.MovedFieldEquals(s.Prefs, key, "x")).CompileSelect().Text;
        var postgres = QueryOn(PostgresProvider.Instance).Where(s => Db.MovedFieldEquals(s.Prefs, key, "x")).CompileSelect().Text;

        Assert.EndsWith("WHERE " + ReadTextOf("prefs") + " = +CAST(@p0 AS text)", sqlite, StringComparison.Ordinal);
        Assert.EndsWith("WHERE (\"prefs\" ->> 'theme') = CAST(@p0 AS text)", postgres, StringComparison.Ordinal);
        Assert.DoesNotContain("+", postgres, StringComparison.Ordinal);
    }

    private static string ReadTextOf(string column) => $"orm_json_text(\"{column}\", 'theme')";
}
