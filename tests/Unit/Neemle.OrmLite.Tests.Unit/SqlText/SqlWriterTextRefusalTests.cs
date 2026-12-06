using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sql;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.SqlText;

// ORML-367 (decision D1 and P1 of the F6 Architecture Decision): a name or a string literal holding a NUL or half of a
// surrogate pair reaches the engine as other text (the driver turns a lone surrogate into U+FFFD), so it names another
// object or holds another value. SqlWriter.Ident and SqlWriter.Str refuse it with an ArgumentException before any
// command exists; every route that writes a name or a literal passes them, the Fragment route of the maintenance
// statements and a hand-driven writer included. Valid text is written exactly as before.
public sealed class SqlWriterTextRefusalTests
{
    private static readonly ISqlProvider[] Providers = [PostgresProvider.Instance, SqliteProvider.Instance];

    // xunit serializes a lone surrogate lossily (two different cases would share one id), so a case carries the
    // code unit as a number and the place it takes in the text, and the test builds the text.
    public static TheoryData<int, string> Defective()
    {
        var data = new TheoryData<int, string>();
        foreach (var unit in new[] { 0, 0xD800, 0xDBFF, 0xDC00, 0xDFFF })
            foreach (var place in new[] { "alone", "start", "middle", "end" })
                data.Add(unit, place);
        return data;
    }

    private static string Place(int unit, string place) => place switch
    {
        "alone" => ((char)unit).ToString(),
        "start" => (char)unit + "tail",
        "middle" => "head" + (char)unit + "tail",
        _ => "head" + (char)unit,
    };

    private static readonly string[] Misplaced = ["\uDC00\uD800", "\uD83D\uD83D\uDE00", "\uD83D\uDE00\uDE00"];

    public static TheoryData<int> Unpaired() => [0, 1, 2];

    [Theory(DisplayName = "an identifier holding a NUL or a lone surrogate is refused, and the message shows it")]
    [MemberData(nameof(Defective))]
    public void An_identifier_with_a_defect_is_refused(int unit, string place)
    {
        var error = Assert.Throws<ArgumentException>(() => new SqlWriter().Ident(Place(unit, place)));
        Assert.Equal("identifier", error.ParamName);
        Assert.Contains("a SQL name holds", error.Message, StringComparison.Ordinal);
        Assert.Contains($"U+{unit:X4}", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain('\0', error.Message);
    }

    [Theory(DisplayName = "a string literal holding a NUL or a lone surrogate is refused, and the message shows it")]
    [MemberData(nameof(Defective))]
    public void A_string_literal_with_a_defect_is_refused(int unit, string place)
    {
        var error = Assert.Throws<ArgumentException>(() => new SqlWriter().Str(Place(unit, place)));
        Assert.Equal("value", error.ParamName);
        Assert.Contains("a SQL string literal holds", error.Message, StringComparison.Ordinal);
        Assert.Contains($"U+{unit:X4}", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain('\0', error.Message);
    }

    [Theory(DisplayName = "halves in the wrong order, or beside a whole pair, are lone halves and are refused")]
    [MemberData(nameof(Unpaired))]
    public void Misplaced_halves_are_refused(int which)
    {
        var text = Misplaced[which];
        Assert.Throws<ArgumentException>(() => new SqlWriter().Ident(text));
        Assert.Throws<ArgumentException>(() => new SqlWriter().Str(text));
    }

    // A lone surrogate cannot be written in an attribute argument (the metadata blob is UTF-8 and would store
    // U+FFFD), so the cases that need one carry its code unit as a number.
    [Theory(DisplayName = "the refusal names the defect and the first offending code unit")]
    [InlineData("a", 0, "b", "NUL character", "U+0000 at index 1", "a<U+0000>b")]
    [InlineData("victim", 0xD800, "", "lone surrogate", "U+D800 at index 6", "victim<U+D800>")]
    [InlineData("v", 0xDC00, "", "lone surrogate", "U+DC00 at index 1", "v<U+DC00>")]
    [InlineData("x", 0xD800, "y\0", "lone surrogate", "U+D800 at index 1", "x<U+D800>y<U+0000>")]
    [InlineData("x\0y", 0xD800, "", "NUL character", "U+0000 at index 1", "x<U+0000>y<U+D800>")]
    public void The_message_names_the_defect_and_the_position(
        string head, int unit, string tail, string defect, string position, string near)
    {
        var name = head + (char)unit + tail;
        var error = Assert.Throws<ArgumentException>(() => new SqlWriter().Ident(name));
        Assert.Contains(defect, error.Message, StringComparison.Ordinal);
        Assert.Contains(position, error.Message, StringComparison.Ordinal);
        Assert.Contains("near \"" + near + "\"", error.Message, StringComparison.Ordinal);
        Assert.Contains("refused, not rewritten", error.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "a long name is shown only around the first defect")]
    public void A_long_name_is_cut_around_the_defect()
    {
        var name = new string('a', 100) + "\uD800" + new string('b', 100);
        var error = Assert.Throws<ArgumentException>(() => new SqlWriter().Ident(name));
        Assert.Contains("at index 100", error.Message, StringComparison.Ordinal);
        var shown = new string('a', 30) + "<U+D800>" + new string('b', 30) + "\"";
        Assert.Contains(shown, error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(new string('a', 31), error.Message, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "the Fragment route (ANALYZE, REINDEX) refuses a defective table name on both providers")]
    [InlineData(0xD800)]
    [InlineData(0xDC00)]
    [InlineData(0)]
    public void The_fragment_route_refuses_a_defective_name(int unit)
    {
        var table = "victim" + (char)unit;
        foreach (var provider in Providers)
            Assert.Throws<ArgumentException>(() => provider.CreateSerializer().Fragment(new TableRef(table)));
    }

    [Theory(DisplayName = "a typed statement naming a defective table, column or literal is refused on both providers")]
    [InlineData(0xD800, 0)]
    [InlineData(0xDC00, 1)]
    [InlineData(0, 2)]
    public void A_typed_statement_with_a_defect_is_refused(int unit, int slot)
    {
        var bad = "x" + (char)unit;
        var (table, column, literal) =
            slot switch { 0 => (bad, "id", "x"), 1 => ("t", bad, "x"), _ => ("t", "id", bad) };
        foreach (var provider in Providers)
        {
            var where = new Where([new Compare(CompareOp.Equal, new ColumnRef("id"), new StringLit(literal))]);
            var select = new Select([new ColumnRef(column)], new TableRef(table), where);
            Assert.Throws<ArgumentException>(() => StatementCompiler.Compile(select, provider, StatementKind.Read));
        }
    }

    [Theory(DisplayName = "valid text is written as before: quotes doubled, unicode, a valid pair, a reserved word")]
    [InlineData("plain", "\"plain\"", "'plain'")]
    [InlineData("a\"b", "\"a\"\"b\"", "'a\"b'")]
    [InlineData("it's", "\"it's\"", "'it''s'")]
    [InlineData("select", "\"select\"", "'select'")]
    [InlineData("Ünï côdé", "\"Ünï côdé\"", "'Ünï côdé'")]
    [InlineData("tab\there", "\"tab\there\"", "'tab\there'")]
    [InlineData("emoji😀", "\"emoji😀\"", "'emoji😀'")]
    [InlineData("😀😀", "\"😀😀\"", "'😀😀'")]
    [InlineData("", "\"\"", "''")]
    public void Valid_text_is_written_unchanged(string text, string quoted, string literal)
    {
        Assert.Equal(quoted, new SqlWriter().Ident(text).ToString());
        Assert.Equal(literal, new SqlWriter().Str(text).ToString());
    }

    [Fact(DisplayName = "a valid surrogate pair is a table name on both providers' Fragment route")]
    public void A_valid_pair_is_a_table_name()
    {
        foreach (var provider in Providers)
            Assert.Equal("\"t😀\"", provider.CreateSerializer().Fragment(new TableRef("t😀")));
    }
}
