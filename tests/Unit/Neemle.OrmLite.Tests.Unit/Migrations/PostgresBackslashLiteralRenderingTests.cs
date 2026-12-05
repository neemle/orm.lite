using System.Reflection;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

/// <summary>
/// ORML-441 on the Unit tier: every string the PostgreSQL provider writes into a statement as a literal is one literal
/// whatever standard_conforming_strings is. With the setting off a backslash in a plain '...' literal starts an escape,
/// so a text that holds one is written as an escape string E'...' with the backslash and the quote doubled; a text
/// without a backslash stays the plain quote-doubled literal, so no rendered statement of the corpus moves.
/// PostgreSQL 19 refuses the off setting on every route (the Integration tripwire), so the rendered text is the
/// evidence.
/// </summary>
public sealed class PostgresBackslashLiteralRenderingTests
{
    private static string Render(Node node) => PostgresProvider.Instance.CreateSerializer().Fragment(node);

    // CustomFieldRead refuses a name outside [A-Za-z_][A-Za-z0-9_]{0,62}, so no instance holds a backslash. The writer
    // still must not depend on that grammar, so the instance is made past it, through its backing field.
    private static CustomFieldRead ReadNamed(CustomFieldKind kind, string field)
    {
        var read = new CustomFieldRead(new ColumnRef("d"), "n", kind);
        var backing = typeof(CustomFieldRead).GetField("_field", BindingFlags.Instance | BindingFlags.NonPublic);
        backing!.SetValue(read, field);
        return read;
    }

    private static CreateIndex KeyIndex(string key) =>
        new("ix", "docs", NodeList.Of([IndexTerm.JsonKeyOf("doc", key).ToNode()]));

    [Theory(DisplayName =
        "ORML-441 AC2 the text literal is an escape string, doubled, exactly when the text holds a backslash")]
    [InlineData("a\\b", "E'a\\\\b'")]
    [InlineData("a\\b'c", "E'a\\\\b''c'")]
    [InlineData("\\", "E'\\\\'")]
    [InlineData("a\\'b", "E'a\\\\''b'")]
    [InlineData("it's", "'it''s'")]
    [InlineData("plain", "'plain'")]
    [InlineData("", "''")]
    public void The_text_literal_follows_the_one_rule(string value, string expected) =>
        Assert.Equal(expected, PostgresSerializer.TextLiteral(value));

    [Theory(DisplayName =
        "ORML-441 AC2 a string literal node, a JSON key and a name in a lowering template follow the same rule")]
    [InlineData("a\\b'c", "E'a\\\\b''c'")]
    [InlineData("a'b", "'a''b'")]
    public void Every_writer_of_a_name_uses_the_rule(string value, string expected)
    {
        Assert.Equal(expected, Render(new StringLit(value)));
        var key = new JsonKeyText(new ColumnRef("doc"), new StringLit(value));
        Assert.Equal("(\"doc\" ->> " + expected + ")", Render(key));
        Assert.Equal(expected, PostgresNames.Text(value).Text);
        var index = Assert.Single(new MigrationBuilder(PostgresProvider.Instance)
            .CreateIndex("ix", "t", IndexTerm.JsonKeyOf("doc", value)).Render(PostgresProvider.Instance));
        Assert.Contains("(\"doc\" ->> " + expected + ")", index);
    }

    [Fact(DisplayName =
        "ORML-441 AC2 a Text and an Instant custom-field read write the field name by the rule")]
    public void A_custom_field_name_is_written_by_the_rule()
    {
        var text = Render(ReadNamed(CustomFieldKind.Text, "a\\b'c"));
        var instant = Render(ReadNamed(CustomFieldKind.Instant, "a\\b'c"));

        Assert.Contains("(\"d\" ->> E'a\\\\b''c')", text);
        Assert.DoesNotContain("->> 'a", text, StringComparison.Ordinal);
        Assert.Equal(3, Count(instant, "(\"d\" ->> E'a\\\\b''c')"));
        Assert.DoesNotContain("->> 'a", instant, StringComparison.Ordinal);
    }

    [Fact(DisplayName =
        "ORML-441 AC2 a field name without a backslash stays the plain quote-doubled literal")]
    public void A_plain_custom_field_name_is_unchanged()
    {
        Assert.Contains("(\"d\" ->> 'n')", Render(ReadNamed(CustomFieldKind.Text, "n")));
        Assert.Contains("(\"d\" ->> 'it''s')", Render(ReadNamed(CustomFieldKind.Text, "it's")));
    }

    [Fact(DisplayName =
        "ORML-441 AC2 a nested statement that holds an escape string is one outer escape string, doubled again")]
    public void A_nested_statement_with_a_backslash_is_an_escape_string()
    {
        var nested = Render(KeyIndex("a\\b"));
        Assert.Equal("CREATE INDEX IF NOT EXISTS \"ix\" ON \"docs\" ((\"doc\" ->> E'a\\\\b'))", nested);

        var outer = Render(new PgExecuteStatement(KeyIndex("a\\b")));

        Assert.Equal("EXECUTE E'CREATE INDEX IF NOT EXISTS \"ix\" ON \"docs\" ((\"doc\" ->> E''a\\\\\\\\b''))'", outer);
    }

    [Fact(DisplayName = "ORML-441 AC2 a nested statement without a backslash is the plain outer literal it was before")]
    public void A_nested_statement_without_a_backslash_is_unchanged()
    {
        var outer = Render(new PgExecuteStatement(KeyIndex("a'b")));

        Assert.Equal("EXECUTE 'CREATE INDEX IF NOT EXISTS \"ix\" ON \"docs\" ((\"doc\" ->> ''a''''b''))'", outer);
    }

    [Fact(DisplayName =
        "ORML-441 AC2 the names of the live-only collision check are escape strings when they hold a backslash")]
    public void A_collision_check_writes_its_names_by_the_rule()
    {
        var create = new CreateIndex("ix\\1", "we\\ird", NodeList.Of([new ColumnRef("k\\1")]), Unique: true);
        var text = string.Join("\n", DdlCompiler.Render(
            [new ReconcileIndexes([new ReconcileIndex(create, NodeList.Of([new ColumnRef("k\\1")]),
                NodeList.Of([new ColumnRef("k\\1")]))])], PostgresProvider.Instance));

        Assert.Contains("to_regclass(E'\"we\\\\ird\"')", text);
        Assert.Contains("ARRAY[E'k\\\\1']", text);
        Assert.Contains("E'ix\\\\1', E'we\\\\ird', E'k\\\\1'", text);
    }

    // The ESCAPE character of a hand-built Like or ILike is a literal that can hold caller text. Rendered as '\' it is
    // an unterminated literal on a PostgreSQL 16 to 18 server with standard_conforming_strings off (42601).
    [Fact(DisplayName = "ORML-441 AC2 a backslash ESCAPE character of Like and ILike is an escape string, doubled")]
    public void A_backslash_escape_character_is_an_escape_string()
    {
        var like = new Like(new ColumnRef("a"), new StringLit("x"), '\\');
        var ilike = new ILike(new ColumnRef("a"), new StringLit("x"), '\\');

        Assert.EndsWith("ESCAPE E'\\\\'", Render(like), StringComparison.Ordinal);
        Assert.EndsWith("ESCAPE E'\\\\'", Render(ilike), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "ORML-441 AC2 the library's own ESCAPE character and a quote stay plain literals")]
    public void The_library_escape_character_is_unchanged()
    {
        var tilde = new Like(new ColumnRef("a"), new StringLit("x"), '~');
        var quote = new ILike(new ColumnRef("a"), new StringLit("x"), '\'');

        Assert.EndsWith("ESCAPE '~'", Render(tilde), StringComparison.Ordinal);
        Assert.EndsWith("ESCAPE ''''", Render(quote), StringComparison.Ordinal);
    }

    private static int Count(string text, string part)
    {
        var count = 0;
        for (var at = text.IndexOf(part, StringComparison.Ordinal); at >= 0;
            at = text.IndexOf(part, at + part.Length, StringComparison.Ordinal)) count++;
        return count;
    }
}
