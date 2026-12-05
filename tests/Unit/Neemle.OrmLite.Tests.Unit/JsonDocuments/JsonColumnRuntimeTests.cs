using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Tests.Unit.Doubles;

namespace Neemle.OrmLite.Tests.Unit.JsonDocuments;

/// <summary>ORML-159 AC1/AC4: the runtime half of a [JsonColumn]: the document helpers, the descriptor writer, and the
/// conversion of a typed value that reaches a Row or a Set.</summary>
public sealed class JsonColumnRuntimeTests
{
    private sealed record Prefs(string Theme);

    private readonly record struct Point(int X);

    private sealed class Setting
    {
        public Guid Id { get; set; }

        public Prefs? Prefs { get; set; }

        public string Name { get; set; } = "";

        public Jsonb? Raw { get; set; }
    }

    private static string Write(Prefs p) => "{\"theme\":\"" + p.Theme + "\"}";

    static JsonColumnRuntimeTests() =>
        OrmMeta.Register<Setting>(EntityDescriptor.Of("Setting", "unit_settings", true)
            .Property("Id", "id", ColumnType.Uuid, false, true)
            .Property("Prefs", "prefs", ColumnType.Json, true, false)
            .Property("Name", "name", ColumnType.Text, false, false)
            .Property("Raw", "raw", ColumnType.Json, true, false)
            .JsonColumn("Prefs", JsonColumns.Writer<Prefs>(Write)));

    private static Query<Setting> Query(FakeDatabase store) => new(store.Context(), _ => new Setting());

    private static int JsonCasts(string sql) => System.Text.RegularExpressions.Regex.Count(sql, "jsonb");

    private static string? Text(object? value) => value switch { Jsonb j => j.Json, null or DBNull => null, _ => value.ToString() };

    [Fact(DisplayName = "AC1 a document is what the codec wrote, and a null value stays null for a class and a struct")]
    public void Documents_follow_the_codec()
    {
        Assert.Equal("{\"theme\":\"dark\"}", JsonColumns.Document(new Prefs("dark"), Write)!.Json);
        Assert.Null(JsonColumns.Document<Prefs>(null, Write));
        Assert.Equal("7", JsonColumns.Document<Point>(new Point(7), p => p.X.ToString(System.Globalization.CultureInfo.InvariantCulture))!.Json);
        Assert.Null(JsonColumns.Document<Point>(null, p => "unused"));
        Assert.Throws<ArgumentNullException>(() => JsonColumns.Document(new Prefs("x"), null!));
        Assert.Throws<ArgumentNullException>(() => JsonColumns.Document<Point>(new Point(1), null!));
        Assert.Throws<ArgumentNullException>(() => JsonColumns.Writer<Prefs>(null!));
    }

    [Fact(DisplayName = "AC1 a writer takes its own type and refuses another by name")]
    public void A_writer_refuses_another_type()
    {
        var writer = JsonColumns.Writer<Prefs>(Write);

        Assert.Equal("{\"theme\":\"a\"}", writer(new Prefs("a")));
        var wrong = Assert.Throws<ArgumentException>(() => writer("{}"));
        Assert.StartsWith(
            "a [JsonColumn] value must be a Prefs, not a String.", wrong.Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "AC1 a descriptor writer needs a JSON property described before it")]
    public void A_descriptor_writer_needs_a_json_property()
    {
        var d = EntityDescriptor.Of("X", "x", true)
            .Property("Id", "id", ColumnType.Uuid, false, true)
            .Property("Doc", "doc", ColumnType.Json, true, false);
        Func<object, string> write = _ => "{}";

        Assert.Throws<ArgumentException>(() => d.JsonColumn("Id", write));
        Assert.Throws<ArgumentException>(() => d.JsonColumn("Missing", write));
        Assert.Throws<ArgumentNullException>(() => d.JsonColumn("Doc", null!));
        Assert.Same(d, d.JsonColumn("Doc", write));
    }

    [Fact(DisplayName = "AC1 a typed value in a Row is written as its document; a Jsonb, a null and another column pass as they are")]
    public async Task A_row_value_is_converted()
    {
        var store = new FakeDatabase();

        await Query(store).InsertManyAsync([
            new Row<Setting>().With(s => s.Id, Guid.Empty).With(s => s.Prefs, new Prefs("dark")).With(s => s.Name, "n")
                .With(s => s.Raw, Jsonb.Parse("[1]")),
            new Row<Setting>().With(s => s.Id, Guid.Empty).With(s => s.Prefs, null).With(s => s.Name, "m")
                .With(s => s.Raw, null),
        ]);

        var executed = Assert.Single(store.Executed);
        Assert.Equal(2, JsonCasts(executed.Text));
        var values = executed.Values.Values.Select(Text).ToList();
        Assert.Contains("{\"theme\":\"dark\"}", values);
        Assert.Contains("[1]", values);
        Assert.Contains("n", values);
        Assert.Equal(2, values.Count(v => v is null));
    }

    [Fact(DisplayName = "AC1 Set and SetCoalesce write a typed value as its document and refuse a value of another type")]
    public async Task A_set_value_is_converted()
    {
        var store = new FakeDatabase();

        await Query(store).Where(s => s.Name == "n").Set(s => s.Prefs, new Prefs("light")).SetCoalesce(s => s.Raw, Jsonb.Parse("{}"))
            .UpdateAsync();
        await Query(store).Where(s => s.Name == "n").SetCoalesce(s => s.Prefs, new Prefs("blue")).UpdateAsync();

        Assert.Contains("{\"theme\":\"light\"}", store.Executed[0].Values.Values.Select(Text));
        Assert.Contains("{}", store.Executed[0].Values.Values.Select(Text));
        Assert.Contains("{\"theme\":\"blue\"}", store.Executed[1].Values.Values.Select(Text));
        Assert.Equal((2, 1), (JsonCasts(store.Executed[0].Text), JsonCasts(store.Executed[1].Text)));
        Assert.Throws<ArgumentException>(() => Query(store).Set(s => s.Prefs, 42));
    }

    [Fact(DisplayName = "AC1 the JSON helpers take a typed JSON column and refuse a column that is not JSON")]
    public void The_helpers_take_a_json_column_only()
    {
        var store = new FakeDatabase();
        string[] any = ["x"];

        Assert.Contains("prefs", Query(store).Where(s => Db.JsonHasKey(s.Prefs, "theme")).CompileSelect().Text, StringComparison.Ordinal);
        Assert.Contains("prefs", Query(store).Where(s => Db.JsonKeyEquals(s.Prefs, "theme", "x", JsonValueOrder.Text)).CompileSelect().Text, StringComparison.Ordinal);
        Assert.Contains("prefs", Query(store).Where(s => Db.JsonArrayContainsString(s.Prefs, "t", "x")).CompileSelect().Text, StringComparison.Ordinal);
        Assert.Contains("prefs", Query(store).Where(s => Db.JsonArrayContainsAny(s.Prefs, "t", any)).CompileSelect().Text, StringComparison.Ordinal);
        Assert.Contains("raw", Query(store).Where(s => Db.JsonHasKey(s.Raw, "k")).CompileSelect().Text, StringComparison.Ordinal);
        var refused = Assert.Throws<NotSupportedException>(() => Query(store).Where(s => Db.JsonHasKey(s.Name, "k")).CompileSelect());
        Assert.Equal("Db.JsonHasKey's first argument must be a JSON column: a Jsonb property or a [JsonColumn] one, and Name is not.",
            refused.Message);
    }

    [Fact(DisplayName = "AC1 the typed JSON helpers are query markers that refuse to run directly")]
    public void The_typed_helpers_are_markers()
    {
        var prefs = new Prefs("x");

        Assert.Throws<InvalidOperationException>(() => Db.JsonKeyEquals(prefs, "k", "v", JsonValueOrder.Text));
        Assert.Throws<InvalidOperationException>(() => Db.JsonHasKey(prefs, "k"));
        Assert.Throws<InvalidOperationException>(() => Db.JsonArrayContainsString(prefs, "k", "v"));
        Assert.Throws<InvalidOperationException>(() => Db.JsonArrayContainsAny(prefs, "k", ["v"]));
    }
}
