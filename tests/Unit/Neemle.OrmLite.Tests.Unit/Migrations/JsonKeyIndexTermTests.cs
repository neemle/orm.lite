using System.Reflection;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Neemle.OrmLite.Tests.Unit.Doubles;

namespace Neemle.OrmLite.Tests.Unit.Migrations;

// ORML-289 AC1 and AC6 on the Unit tier: IndexTerm.JsonKeyOf builds the node the query layer builds for the same key and
// both providers write it; the key is a literal, never SQL text. No engine runs here.
public sealed class JsonKeyIndexTermTests
{
    private sealed class Setting
    {
        public Guid Id { get; set; }

        public Jsonb? Prefs { get; set; }
    }

    static JsonKeyIndexTermTests() =>
        OrmMeta.Register<Setting>(EntityDescriptor.Of("Setting", "jk_settings", true)
            .Property("Id", "id", ColumnType.Uuid, false, true)
            .Property("Prefs", "prefs", ColumnType.Json, true, false));

    public static TheoryData<string> Providers => new() { PostgresProvider.Instance.Id, SqliteProvider.Instance.Id };

    private static ISqlProvider Provider(string id) =>
        id == PostgresProvider.Instance.Id ? PostgresProvider.Instance : SqliteProvider.Instance;

    private static string Text(ISqlProvider provider, params IndexTerm[] terms) =>
        Assert.Single(new MigrationBuilder(provider).CreateIndex("ix", "t", terms).Render(provider));

    private static Query<Setting> QueryOn(ISqlProvider provider) =>
        new(new OrmContext(new FakeDatabase().Source(), provider), _ => new Setting());

    private static string Expression(string index)
    {
        // "CREATE INDEX IF NOT EXISTS "ix" ON "t" (<expression>)" -> <expression>
        var open = index.IndexOf(" (", StringComparison.Ordinal) + 2;
        return index[open..^1];
    }

    [Theory(DisplayName = "AC1 the Text term renders the expression the moved-field read renders for the same literal key")]
    [MemberData(nameof(Providers))]
    public void Text_term_is_the_moved_field_read(string id)
    {
        var provider = Provider(id);
        var key = new MovedFieldKey("theme");
        var statement = QueryOn(provider).Where(s => Db.MovedFieldEquals(s.Prefs, key, "x")).CompileSelect().Text;

        var expression = Expression(Text(provider, IndexTerm.JsonKeyOf("prefs", "theme")));

        Assert.Contains(expression, statement, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "AC1 the Number and Boolean terms render the Db.JsonKeyEquals read with the literal key in place of the bound key")]
    [InlineData("postgres", JsonValueOrder.Number)]
    [InlineData("postgres", JsonValueOrder.Boolean)]
    [InlineData("sqlite", JsonValueOrder.Number)]
    [InlineData("sqlite", JsonValueOrder.Boolean)]
    public void Typed_terms_are_the_comparable_read(string id, JsonValueOrder order)
    {
        var provider = Provider(id);
        var compiled = QueryOn(provider).Where(s => Db.JsonKeyEquals(s.Prefs, "size", "1", order)).CompileSelect();
        var key = compiled.Parameters.Single(p => Equals(p.Value, "size"));
        var statement = compiled.Text.Replace(Marker(provider, key), "'size'", StringComparison.Ordinal);

        // PostgreSQL refuses the typed term by capability, so both are written by the serializer, which does not check one.
        var node = new CreateIndex("ix", "t", NodeList.Of([IndexTerm.JsonKeyOf("prefs", "size", order).ToNode()]));
        var expression = Expression(provider.CreateSerializer().Serialize(node).Text);

        Assert.Contains(expression, statement, StringComparison.Ordinal);
    }

    // Both providers write a bound parameter as "@" and its name.
    private static string Marker(ISqlProvider provider, StatementParameter parameter) => "@" + parameter.Name;

    [Theory(DisplayName = "AC1 the term writes the document column, the key as a quoted literal and the direction on both providers")]
    [InlineData("postgres", "CREATE INDEX IF NOT EXISTS \"ix\" ON \"t\" ((\"doc\" ->> 'k'))")]
    [InlineData("sqlite", "CREATE INDEX IF NOT EXISTS \"ix\" ON \"t\" (orm_json_text(\"doc\", 'k'))")]
    public void Text_term_text(string id, string expected) =>
        Assert.Equal(expected, Text(Provider(id), IndexTerm.JsonKeyOf("doc", "k")));

    [Theory(DisplayName = "AC1 a Number and a Boolean term write the typed read on SQLite")]
    [InlineData(JsonValueOrder.Number, "orm_json_number")]
    [InlineData(JsonValueOrder.Boolean, "orm_json_boolean")]
    public void Typed_sqlite_text(JsonValueOrder order, string function) =>
        Assert.Equal(
            "CREATE INDEX IF NOT EXISTS \"ix\" ON \"t\" (" + function + "(orm_json_text(\"doc\", 'k')) DESC)",
            Text(SqliteProvider.Instance, IndexTerm.JsonKeyOf("doc", "k", order) with { Descending = true }));

    [Theory(DisplayName = "AC1 the Text term composes with DESC, a collation and lower, and with a plain column beside it")]
    [MemberData(nameof(Providers))]
    public void Text_term_composes(string id)
    {
        var provider = Provider(id);
        var plain = Text(provider, (IndexTerm.JsonKeyOf("doc", "k") with { Descending = true }).Collate("NOCASE"), IndexTerm.Asc("c"));
        var lowered = Text(provider, IndexTerm.JsonKeyOf("doc", "k") with { Lower = true });

        Assert.Contains("DESC", plain);
        Assert.Contains("\"c\"", plain);
        Assert.Contains("COLLATE", plain);
        Assert.Contains("lower(", lowered);
    }

    [Theory(DisplayName = "AC6 a key with a quote, a backslash, a dollar tag and non-BMP text is one quoted literal")]
    [MemberData(nameof(Providers))]
    public void Key_is_a_literal(string id)
    {
        var provider = Provider(id);

        var text = Text(provider, IndexTerm.JsonKeyOf("doc", "a'b\\c$orm$;--)%@?$1\n\U0001F600"));

        // PostgreSQL writes text with a backslash as an escape string, the backslash doubled; the quote is doubled everywhere.
        var literal = provider.Id == "postgres"
            ? "E'a''b\\\\c$orm$;--)%@?$1\n\U0001F600'"
            : "'a''b\\c$orm$;--)%@?$1\n\U0001F600'";
        Assert.Contains(literal, text, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "AC1 the empty key and a 10000-character key are accepted")]
    [MemberData(nameof(Providers))]
    public void Empty_and_long_keys(string id)
    {
        var provider = Provider(id);

        Assert.Contains("''", Text(provider, IndexTerm.JsonKeyOf("doc", "")));
        Assert.Contains(new string('k', 10000), Text(provider, IndexTerm.JsonKeyOf("doc", new string('k', 10000))));
    }

    [Fact(DisplayName = "AC1 JsonKeyOf refuses a null or empty column, a null key, a NUL, a lone surrogate and an undefined order, by name")]
    public void Refusals()
    {
        Assert.Equal("column", Assert.ThrowsAny<ArgumentException>(() => IndexTerm.JsonKeyOf(null!, "k")).ParamName);
        Assert.Equal("column", Assert.ThrowsAny<ArgumentException>(() => IndexTerm.JsonKeyOf("", "k")).ParamName);
        Assert.Equal("key", Assert.ThrowsAny<ArgumentException>(() => IndexTerm.JsonKeyOf("doc", null!)).ParamName);
        var nul = Assert.Throws<ArgumentException>(() => IndexTerm.JsonKeyOf("doc", "a\0b"));
        Assert.Equal("key", nul.ParamName);
        Assert.Contains("NUL", nul.Message);
        var lone = Assert.Throws<ArgumentException>(() => IndexTerm.JsonKeyOf("doc", "a\uD83Db"));
        Assert.Contains("lone surrogate", lone.Message);
        Assert.Equal("order", Assert.ThrowsAny<ArgumentException>(() => IndexTerm.JsonKeyOf("doc", "k", (JsonValueOrder)9)).ParamName);
    }

    [Theory(DisplayName = "AC1 a number or a flag has no text to lower or collate: both are refused by name: "
        + "Collate at the call, a with-expression term where the node is built")]
    [InlineData(JsonValueOrder.Number)]
    [InlineData(JsonValueOrder.Boolean)]
    public void Lower_and_collate_need_text(JsonValueOrder order)
    {
        var lowered = IndexTerm.JsonKeyOf("doc", "k", order) with { Lower = true };

        Assert.Contains("lower", Assert.Throws<ArgumentException>(lowered.ToNode).Message, StringComparison.OrdinalIgnoreCase);
        // ORML-412 S4 (701.1): Collate refuses at the call now, so the call moves inside the assertion; the ToNode
        // backstop for a collation a with-expression sets is pinned in IndexTermTypedReadRefusalTests.
        var collated = Assert.Throws<ArgumentException>(() => IndexTerm.JsonKeyOf("doc", "k", order).Collate("C"));
        Assert.Contains("collat", collated.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact(DisplayName = "AC1 the term keeps the five-parameter constructor, Deconstruct and Of, and the two new members are internal-init properties")]
    public void Shape_is_additive()
    {
        var type = typeof(IndexTerm);

        Assert.NotNull(type.GetConstructor([typeof(string), typeof(bool), typeof(NullsPlacement), typeof(string), typeof(bool)]));
        Assert.NotNull(type.GetMethod("Deconstruct"));
        Assert.Equal(5, type.GetMethod("Deconstruct")!.GetParameters().Length);
        Assert.Equal(5, type.GetMethod("Of")!.GetParameters().Length);
        foreach (var name in new[] { "JsonKey", "JsonOrder" })
        {
            var property = type.GetProperty(name, BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic)!;
            Assert.True(property.GetMethod!.IsPublic);
            Assert.False(property.SetMethod!.IsPublic);
        }
        var factory = type.GetMethod("JsonKeyOf")!;
        Assert.Equal([typeof(string), typeof(string), typeof(JsonValueOrder)], factory.GetParameters().Select(p => p.ParameterType));
        Assert.True(factory.GetParameters()[2].IsOptional);
        Assert.Equal(JsonValueOrder.Text, factory.GetParameters()[2].DefaultValue);
    }

    [Fact(DisplayName = "AC3 a JSON term is not a key, is its own identity, and the identity of every other term is unchanged")]
    public void Identity_and_key()
    {
        Assert.False(IndexTerm.JsonKeyOf("doc", "k").IsKey);
        Assert.True(IndexTerm.Asc("c").IsKey);
        Assert.Equal("c:plain:asc:Unspecified:", IndexTerm.Asc("c").Identity);
        Assert.Equal("c:lowered:desc:First:NOCASE", (IndexTerm.LowerOf("c") with { Descending = true }).NullsFirst().Collate("NOCASE").Identity);
        Assert.Equal("doc:plain:asc:Unspecified::json:Text:1:k", IndexTerm.JsonKeyOf("doc", "k").Identity);
        Assert.Equal("doc:plain:asc:Unspecified::json:Number:0:", IndexTerm.JsonKeyOf("doc", "", JsonValueOrder.Number).Identity);
    }

    [Fact(DisplayName = "AC3 the key's length prefix keeps two different term lists from sharing an identity, and the index-set hash follows the key")]
    public void Identity_cannot_be_forged()
    {
        var one = IndexTerm.JsonKeyOf("doc", "a,doc:plain:asc:Unspecified::json:Text:1:b");
        var two = new[] { IndexTerm.JsonKeyOf("doc", "a"), IndexTerm.JsonKeyOf("doc", "b") };

        Assert.NotEqual(one.Identity, string.Join(",", two.Select(t => t.Identity)));
        Assert.NotEqual(IndexTerm.JsonKeyOf("doc", "a"), IndexTerm.JsonKeyOf("doc", "b"));
        Assert.NotEqual(IndexTerm.JsonKeyOf("doc", "a"), IndexTerm.JsonKeyOf("doc", "a", JsonValueOrder.Number));
        Assert.NotEqual(new IndexTerm("doc"), IndexTerm.JsonKeyOf("doc", "a"));
        Assert.Equal(IndexTerm.JsonKeyOf("doc", "a"), IndexTerm.JsonKeyOf("doc", "a"));
    }
}
