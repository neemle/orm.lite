using System.Data.Common;
using System.Reflection;
using Neemle.JsonLite;
using Neemle.OrmLite.Nodes;
using Neemle.OrmLite.Postgres;
using Neemle.OrmLite.Sqlite;
using Neemle.OrmLite.Tests.Unit.Doubles;

namespace Neemle.OrmLite.Tests.Unit.CustomFieldTests;

/// <summary>
/// ORML-310 AC4, AC6 and AC7 on the rendered statements (Unit tier, provider doubles): SetCustomField and RemoveCustomField
/// change one key in one UPDATE, the name and the value are bound and never inlined, every name the grammar allows works
/// (upper case and 63 characters included), a bad name or a value of another type is refused before any statement, a
/// provider without the JSON capability refuses by name, and the statement is the library's own (it runs through the
/// public executor).
/// </summary>
public sealed class CustomFieldStatementTests
{
    private sealed class Doc
    {
        public Guid Id { get; set; }

        public string Name { get; set; } = "";

        public CustomFields Fields { get; set; } = new();

        public Jsonb? Other { get; set; }
    }

    static CustomFieldStatementTests() =>
        OrmMeta.Register<Doc>(EntityDescriptor.Of("Doc", "unit_custom_docs", true)
            .Property("Id", "id", ColumnType.Uuid, false, true)
            .Property("Name", "name", ColumnType.Text, false, false)
            .Property("Fields", "fields", ColumnType.Json, false, false)
            .Property("Other", "other", ColumnType.Json, true, false)
            .JsonColumn("Fields", CustomFields.Writer));

    // PostgreSQL as it renders, with the JSON document taken away.
    private sealed class NoJsonProvider : ISqlProvider
    {
        public string Id => "nojson";

        public CapabilitySet Capabilities => PostgresProvider.Instance.Capabilities.With(Capability.JsonDocument, Support.None);

        public ISerializer CreateSerializer() => PostgresProvider.Instance.CreateSerializer();

        public Node Lower(Node tree) => PostgresProvider.Instance.Lower(tree);

        public Task StampActorAsync(DbConnection connection, DbActorValue actor, CancellationToken ct) => Task.CompletedTask;
    }

    private const string Marker = "zz_marker_name";

    private const string Hostile = "x'; DROP TABLE unit_custom_docs; --";

    public static TheoryData<string> Providers => new() { { "postgres" }, { "sqlite" } };

    private static ISqlProvider ProviderOf(string id) => id == "postgres" ? PostgresProvider.Instance : SqliteProvider.Instance;

    private static Query<Doc> Query(FakeDatabase store, string provider) =>
        new(new OrmContext(store.Source(), ProviderOf(provider)), _ => new Doc());

    private static Statement Set<TValue>(string provider, string name, TValue? value, FakeDatabase? store = null) =>
        Query(store ?? new FakeDatabase(), provider).Where(d => d.Name == "n").SetCustomField(d => d.Fields, name, value).CompileUpdate();

    private static Statement Remove(string provider, string name, FakeDatabase? store = null) =>
        Query(store ?? new FakeDatabase(), provider).Where(d => d.Name == "n").RemoveCustomField(d => d.Fields, name).CompileUpdate();

    private static string? TextOf(object? value) => value switch { Jsonb j => j.Json, null or DBNull => null, _ => value.ToString() };

    private static IEnumerable<string?> Texts(Statement statement) => statement.Parameters.Select(p => TextOf(p.Value));

    // A Statement's equality compares its parameter list by reference, so two statements are the same when their text and
    // every parameter value are.
    private static void SameStatement(Statement expected, Statement actual)
    {
        Assert.Equal(expected.Text, actual.Text);
        Assert.Equal(Texts(expected), Texts(actual));
    }

    [Theory(DisplayName = "AC4 SetCustomField is one UPDATE that merges a one-key patch into the column; the name and the value are bound, never inlined")]
    [MemberData(nameof(Providers))]
    public void Set_merges_one_key_and_binds_it(string provider)
    {
        var statement = Set(provider, Marker, Hostile);

        Assert.StartsWith("UPDATE \"unit_custom_docs\" SET \"fields\" =", statement.Text, StringComparison.Ordinal);
        Assert.DoesNotContain(Marker, statement.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("DROP", statement.Text, StringComparison.Ordinal);
        Assert.Contains("\"name\"", statement.Text, StringComparison.Ordinal);
        Assert.Equal(1, statement.Text.Split("SET ").Length - 1);
        var patch = Assert.Single(statement.Parameters, p => p.Value is Jsonb);
        Assert.Equal(JsonLiteValue.Object((Marker, Hostile)), JsonLiteValue.Parse(((Jsonb)patch.Value!).Json));
        Assert.Contains("n", Texts(statement));
        Assert.Equal(StatementKind.Write, statement.Kind);
    }

    [Theory(DisplayName = "AC4 RemoveCustomField removes one key from the column (an empty object for NULL), the name a bound parameter that is not lower-cased")]
    [MemberData(nameof(Providers))]
    public void Remove_binds_the_name_as_given(string provider)
    {
        var statement = Remove(provider, "Colour_ZZ");

        Assert.StartsWith("UPDATE \"unit_custom_docs\" SET \"fields\" =", statement.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("Colour_ZZ", statement.Text, StringComparison.Ordinal);
        Assert.DoesNotContain("colour_zz", statement.Text, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Colour_ZZ", Texts(statement));
        Assert.Contains("coalesce", statement.Text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(statement.Parameters, p => p.Value is Jsonb);
    }

    [Theory(DisplayName = "AC4 every name the grammar allows works in both calls: lower and upper case, underscore first and 63 characters")]
    [MemberData(nameof(Providers))]
    public void Every_legal_name_works(string provider)
    {
        foreach (var name in new[] { "a", "_", "Colour", "UPPER_9", "_9", "A" + new string('z', 62) })
        {
            Assert.Equal(JsonLiteValue.Object((name, 1)),
                JsonLiteValue.Parse(((Jsonb)Assert.Single(Set(provider, name, 1).Parameters, p => p.Value is Jsonb).Value!).Json));
            Assert.Contains(name, Texts(Remove(provider, name)));
        }
    }

    [Theory(DisplayName = "AC4 setting null removes the key: the statement is the one RemoveCustomField makes, never a merged null")]
    [MemberData(nameof(Providers))]
    public void Null_is_a_removal(string provider)
    {
        var removed = Remove(provider, "k");

        SameStatement(removed, Set<string>(provider, "k", null));
        SameStatement(removed, Set(provider, "k", JsonLiteValue.Null));
        SameStatement(removed, Set<IReadOnlyList<string>>(provider, "k", null));
        Assert.DoesNotContain(Set(provider, "k", 1).Parameters, p => p.Value is null);
    }

    [Fact(DisplayName = "AC4 each value type is written as its JSON in the one-key patch, numbers by their text")]
    public void Values_are_written_as_json()
    {
        string Patch<T>(T value) => ((Jsonb)Assert.Single(Set("postgres", "k", value).Parameters, p => p.Value is Jsonb).Value!).Json;
        var id = Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e");

        Assert.Equal("{\"k\":\"x\"}", Patch("x"));
        Assert.Equal("{\"k\":true}", Patch(true));
        Assert.Equal("{\"k\":-3}", Patch(-3));
        Assert.Equal("{\"k\":9000000000}", Patch(9_000_000_000L));
        Assert.Equal("{\"k\":1.50}", Patch(1.50m));
        Assert.Equal("{\"k\":0.1}", Patch(0.1d));
        Assert.Equal("{\"k\":\"0f8fad5b-d9cb-469f-a165-70867728950e\"}", Patch(id));
        Assert.Equal("{\"k\":\"2026-02-28\"}", Patch(new DateOnly(2026, 2, 28)));
        Assert.Equal("{\"k\":\"2026-12-03T10:30:15.2500000\\u002B05:30\"}",
            Patch(new DateTimeOffset(2026, 12, 3, 10, 30, 15, 250, TimeSpan.FromMinutes(330))));
        Assert.Equal("{\"k\":[\"b\",\"a\"]}", Patch<IReadOnlyList<string>>(["b", "a"]));
        Assert.Equal("{\"k\":{\"x\":[1]}}", Patch(JsonLiteValue.Parse("{\"x\":[1]}")));
    }

    [Theory(DisplayName = "AC6 a bad name is an ArgumentException before any statement, in both calls, on both providers")]
    [MemberData(nameof(Providers))]
    public void A_bad_name_is_refused_before_any_statement(string provider)
    {
        var store = new FakeDatabase();
        foreach (var name in new[] { "", "1a", "a-b", "café", new string('a', 64), Hostile })
        {
            var q = Query(store, provider).Where(d => d.Name == "n");
            Assert.Contains("[A-Za-z_][A-Za-z0-9_]{0,62}", Assert.Throws<ArgumentException>(() => q.SetCustomField(d => d.Fields, name, 1)).Message, StringComparison.Ordinal);
            Assert.Throws<ArgumentException>(() => q.SetCustomField<string>(d => d.Fields, name, null));
            Assert.Throws<ArgumentException>(() => q.RemoveCustomField(d => d.Fields, name));
            Assert.Throws<InvalidOperationException>(() => q.CompileUpdate());
        }
        Assert.Throws<ArgumentNullException>(() => Query(store, provider).RemoveCustomField(d => d.Fields, null!));
        Assert.Empty(store.Executed);
    }

    [Fact(DisplayName = "AC6 after a refused name the same query takes a good one and runs it")]
    public async Task A_refused_name_leaves_the_query_usable()
    {
        var store = new FakeDatabase();
        var q = Query(store, "postgres").Where(d => d.Name == "n");

        Assert.Throws<ArgumentException>(() => q.SetCustomField(d => d.Fields, "1a", 1));
        await q.SetCustomField(d => d.Fields, "ok", 1).UpdateAsync();

        Assert.Single(store.Executed);
    }

    [Fact(DisplayName = "AC3 a value of a type outside the eleven is a CustomFieldException before any statement; a missing selector is refused")]
    public void An_unsupported_value_is_refused_before_any_statement()
    {
        var store = new FakeDatabase();
        var q = Query(store, "postgres").Where(d => d.Name == "n");

        Assert.Equal("Single", Assert.Throws<CustomFieldException>(() => q.SetCustomField(d => d.Fields, "k", 1.5f)).Expected);
        Assert.Throws<CustomFieldException>(() => q.SetCustomField(d => d.Fields, "k", new List<string>()));
        Assert.Throws<ArgumentException>(() => q.SetCustomField(d => d.Fields, "k", double.NaN));
        Assert.Throws<ArgumentNullException>(() => q.SetCustomField<int>(null!, "k", 1));
        Assert.Throws<ArgumentNullException>(() => q.RemoveCustomField(null!, "k"));
        Assert.Empty(store.Executed);
    }

    [Fact(DisplayName = "AC7 a provider without JsonDocument refuses both calls by name before any statement")]
    public void A_provider_without_json_refuses_by_name()
    {
        var store = new FakeDatabase();
        Query<Doc> Bare() => new(new OrmContext(store.Source(), new NoJsonProvider()), _ => new Doc());

        var set = Assert.Throws<CapabilityNotSupportedException>(() => Bare().Where(d => d.Name == "n").SetCustomField(d => d.Fields, "k", 1));
        var remove = Assert.Throws<CapabilityNotSupportedException>(() => Bare().Where(d => d.Name == "n").RemoveCustomField(d => d.Fields, "k"));
        var cleared = Assert.Throws<CapabilityNotSupportedException>(() => Bare().Where(d => d.Name == "n").SetCustomField<string>(d => d.Fields, "k", null));

        foreach (var refusal in new[] { set, remove, cleared })
        {
            Assert.Equal(Capability.JsonDocument, refusal.Capability);
            Assert.Equal("nojson", refusal.Provider);
        }
        Assert.Empty(store.Executed);
        Assert.All(new[] { nameof(Query<Doc>.SetCustomField), nameof(Query<Doc>.RemoveCustomField) }, name =>
            Assert.Contains(typeof(Query<Doc>).GetMethods().Where(m => m.Name == name),
                m => m.GetCustomAttributes<RequiresCapabilityAttribute>().Any(a => a.Capability == Capability.JsonDocument)));
    }

    [Theory(DisplayName = "AC4 one key per column per UPDATE: a second custom field call, or a Set of the column, is refused; the statement needs a Where")]
    [MemberData(nameof(Providers))]
    public void One_key_per_column_per_update(string provider)
    {
        var store = new FakeDatabase();
        var set = Query(store, provider).Where(d => d.Name == "n").SetCustomField(d => d.Fields, "a", 1);

        Assert.Throws<InvalidOperationException>(() => set.SetCustomField(d => d.Fields, "b", 2));
        Assert.Throws<InvalidOperationException>(() => set.RemoveCustomField(d => d.Fields, "b"));
        Assert.Throws<InvalidOperationException>(() => Query(store, provider).Set(d => d.Fields, new CustomFields()).SetCustomField(d => d.Fields, "a", 1));
        Assert.Contains("requires a Where", Assert.Throws<InvalidOperationException>(() => Query(store, provider).SetCustomField(d => d.Fields, "a", 1).CompileUpdate()).Message, StringComparison.Ordinal);
        Assert.Contains("requires a Where", Assert.Throws<InvalidOperationException>(() => Query(store, provider).RemoveCustomField(d => d.Fields, "a").CompileUpdate()).Message, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "AC4 the statement is the library's own: the public executor runs it, the same text the compile returned")]
    public async Task The_statement_runs_through_the_public_executor()
    {
        var store = new FakeDatabase();
        var context = new OrmContext(store.Source(), PostgresProvider.Instance);
        var statement = new Query<Doc>(context, _ => new Doc()).Where(d => d.Name == "n").SetCustomField(d => d.Fields, "k", 1).CompileUpdate();

        await context.ExecuteAsync(statement);
        await context.ExecuteAsync(Remove("postgres", "k"));

        Assert.Equal(2, store.Executed.Count);
        Assert.Equal(statement.Text, store.Executed[0].Text);
    }

    [Fact(DisplayName = "AC4 a whole-entity value in Set or a Row is written as the bag's document; a Jsonb and a null pass as they are")]
    public async Task A_bag_in_a_set_or_row_is_its_document()
    {
        var store = new FakeDatabase();
        var bag = new CustomFields().Set("b", 2).Set("a", 1);

        await Query(store, "postgres").Where(d => d.Name == "n").Set(d => d.Fields, bag).UpdateAsync();
        await Query(store, "postgres").InsertManyAsync([
            new Row<Doc>().With(d => d.Id, Guid.Empty).With(d => d.Name, "m").With(d => d.Fields, bag),
            new Row<Doc>().With(d => d.Id, Guid.Empty).With(d => d.Name, "o").With(d => d.Fields, new CustomFields()),
        ]);

        Assert.Contains("{\"a\":1,\"b\":2}", store.Executed[0].Values.Values.Select(TextOf));
        Assert.Equal(["{\"a\":1,\"b\":2}", "{}"], store.Executed[1].Values.Values.Select(TextOf).Where(v => v is not null && v.StartsWith('{')));
        Assert.Throws<ArgumentException>(() => Query(store, "postgres").Set(d => d.Fields, "{}"));
    }

    [Fact(DisplayName = "CX4 the new public members take no SQL text: the only string parameters are a field name and the stored document text")]
    public void The_surface_takes_no_sql_text()
    {
        var members = new[] { typeof(CustomFields), typeof(Query<>) }
            .SelectMany(t => t.GetMembers(BindingFlags.Public | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            .OfType<MethodBase>()
            .Where(m => m.DeclaringType == typeof(CustomFields) || m.Name is "SetCustomField" or "RemoveCustomField")
            .ToList();

        Assert.NotEmpty(members);
        foreach (var method in members)
            foreach (var parameter in method.GetParameters().Where(p => p.ParameterType == typeof(string)))
                Assert.Contains(parameter.Name, new[] { "name", "json" });
        Assert.Equal(["Count", "Names"], typeof(CustomFields).GetProperties(BindingFlags.Public | BindingFlags.Instance).Select(p => p.Name).Order());
    }
}
