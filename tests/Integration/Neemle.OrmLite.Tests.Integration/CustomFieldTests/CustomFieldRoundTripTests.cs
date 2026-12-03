using Neemle.JsonLite;
using Neemle.OrmLite.Generated;
using Neemle.OrmLite.Tests.Integration.Model;
using Neemle.OrmLite.Tests.Integration.WriteModel;

namespace Neemle.OrmLite.Tests.Integration.CustomFieldTests;

/// <summary>
/// ORML-310 AC1 to AC5 on a real engine: the hidden column of custom fields, every value type through every write path and
/// back, a stored value that does not fit, the one-key writes that leave a concurrently committed key alone, and the row
/// history of a changed field.
/// </summary>
public abstract class CustomFieldRoundTripTests<TEngine>(TEngine engine) : EngineTests<TEngine>(engine) where TEngine : Engine
{
    private static readonly Guid Ident = Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e");

    private static readonly DateTimeOffset Moment = new(2026, 12, 3, 10, 30, 15, 250, TimeSpan.FromMinutes(330));

    private static readonly GraphSavePlan Plan = new(GraphSaveIntents.Empty, GraphSavePermissions.None,
        new GraphSaveLimits(new GraphSaveTraversalLimits(8, 20, 20), new GraphSaveWorkLimits(20, 20, 50)));

    /// <summary>The declared type, whether it is NOT NULL, and the default expression of a column, read from this engine's catalogue.</summary>
    protected abstract Task<(string Type, bool NotNull, string? Default)> ColumnAsync(string table, string column);

    protected abstract string ExpectedType { get; }

    /// <summary>True when the column is guarded against a text that is no JSON document (jsonb itself, or CHECK json_valid).</summary>
    protected abstract Task<bool> GuardsAgainstMalformedJsonAsync(string table, string column);

    private static CustomFields All() => new CustomFields()
        .Set("text", "a \"quoted\" é text")
        .Set("flag", true)
        .Set("small", -7)
        .Set("big", 9_000_000_000L)
        .Set("price", 1.50m)
        .Set("ratio", 0.1d)
        .Set("ident", Ident)
        .Set("day", new DateOnly(2026, 2, 28))
        .Set("moment", Moment)
        .Set<IReadOnlyList<string>>("tags", ["b", "a", "b"])
        .Set("any", JsonLiteValue.Parse("{\"x\":[1,2.50,null]}"));

    private static void AssertAll(CustomFields back)
    {
        Assert.Equal(11, back.Count);
        Assert.Equal("a \"quoted\" é text", back.Get<string>("text"));
        Assert.True(back.Get<bool>("flag"));
        Assert.Equal(-7, back.Get<int>("small"));
        Assert.Equal(9_000_000_000L, back.Get<long>("big"));
        Assert.Equal("1.50", back.Get<decimal>("price").ToString(System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(0.1d, back.Get<double>("ratio"));
        Assert.Equal(Ident, back.Get<Guid>("ident"));
        Assert.Equal(new DateOnly(2026, 2, 28), back.Get<DateOnly>("day"));
        var moment = back.Get<DateTimeOffset>("moment");
        Assert.Equal(Moment, moment);
        Assert.Equal(TimeSpan.FromMinutes(330), moment.Offset);
        Assert.Equal(["b", "a", "b"], back.Get<IReadOnlyList<string>>("tags"));
        Assert.Equal(JsonLiteValue.Parse("{\"x\":[1,2.50,null]}"), back.Get<JsonLiteValue>("any"));
    }

    private static CustomDoc New(string name, CustomFields? fields = null) =>
        new() { Id = Guid.NewGuid(), Name = name, Fields = fields ?? new CustomFields() };

    private Task<string?> StoredAsync(string name) =>
        Engine.TextAsync("SELECT fields FROM it_custom_docs WHERE name = '" + name + "'");

    private static async Task<CustomFields> FieldsAsync(OrmContext db, Guid id) => (await CustomDocOrm.GetAsync(db, id))!.Fields;

    [SkippableFact(DisplayName = "AC1 the column is hidden NOT NULL JSON with the empty object as its default, guarded against malformed text")]
    public async Task The_column_is_not_null_json_with_an_empty_default()
    {
        _ = Db;
        var (type, notNull, def) = await ColumnAsync("it_custom_docs", "fields");

        Assert.Equal(ExpectedType, type, ignoreCase: true);
        Assert.True(notNull);
        Assert.Contains("{}", def, StringComparison.Ordinal);
        Assert.True(await GuardsAgainstMalformedJsonAsync("it_custom_docs", "fields"));
        var named = await ColumnAsync("it_custom_soft", "extra");
        Assert.True(named.NotNull);
    }

    [SkippableFact(DisplayName = "AC1 an entity that sets no field reads an empty bag and stores the empty object")]
    public async Task An_empty_bag_is_the_empty_object()
    {
        var db = Db;
        var doc = New("empty");
        await CustomDocOrm.InsertAsync(db, doc);

        var read = (await CustomDocOrm.GetAsync(db, doc.Id))!;

        Assert.Equal(0, read.Fields.Count);
        Assert.Equal("{}", await StoredAsync("empty"));
    }

    [SkippableFact(DisplayName = "AC2 every value type round-trips through insert, update, upsert, InsertMany, graph save and read; decimal keeps its scale")]
    public async Task Every_value_type_round_trips_through_every_write_path()
    {
        var db = Db;

        var inserted = New("insert", All());
        await CustomDocOrm.InsertAsync(db, inserted);
        AssertAll(await FieldsAsync(db, inserted.Id));

        var updated = New("update", new CustomFields().Set("old", 1));
        await CustomDocOrm.InsertAsync(db, updated);
        updated.Fields = All();
        await CustomDocOrm.UpdateAsync(db, updated);
        var afterUpdate = await FieldsAsync(db, updated.Id);
        AssertAll(afterUpdate);
        Assert.False(afterUpdate.Contains("old"));

        var upsertId = Guid.NewGuid();
        Row<CustomDoc> Row(CustomFields fields) =>
            new Row<CustomDoc>().With(d => d.Id, upsertId).With(d => d.Name, "upsert").With(d => d.Fields, fields);
        await CustomDocOrm.Query(db).UpsertAsync(Row(new CustomFields().Set("first", 1)), [d => d.Id], OnConflict.DoNothing);
        Assert.Equal(1, (await FieldsAsync(db, upsertId)).Get<int>("first"));
        await CustomDocOrm.Query(db).UpsertAsync(Row(All()), [d => d.Id], OnConflict.DoUpdate, [UpsertSet<CustomDoc>.Inserted(d => d.Fields)]);
        AssertAll(await FieldsAsync(db, upsertId));

        var manyId = Guid.NewGuid();
        Assert.Equal(1, await CustomDocOrm.Query(db).InsertManyAsync(
            [new Row<CustomDoc>().With(d => d.Id, manyId).With(d => d.Name, "many").With(d => d.Fields, All())]));
        AssertAll(await FieldsAsync(db, manyId));

        var graph = New("graph", All());
        await GraphSave.SaveAsync(db, new GraphSaveRequest<CustomDoc>(graph, GraphSaveIntent.Insert, Plan));
        AssertAll(await FieldsAsync(db, graph.Id));
        graph.Fields = new CustomFields().Set("graph", true);
        await GraphSave.SaveAsync(db, new GraphSaveRequest<CustomDoc>(graph, GraphSaveIntent.Update, Plan));
        Assert.Equal(["graph"], (await FieldsAsync(db, graph.Id)).Names);
    }

    [SkippableFact(DisplayName = "AC2 the stored document is the object the bag wrote, whatever order the fields were set in, and a null bag is stored as the empty object")]
    public async Task The_stored_document_is_the_bags_object()
    {
        var db = Db;
        var doc = New("stored", new CustomFields().Set("b", 2).Set("a", 1));
        await CustomDocOrm.InsertAsync(db, doc);
        var nulled = New("nulled");
        nulled.Fields = null!;
        await CustomDocOrm.InsertAsync(db, nulled);

        Assert.True(Jsonb.SameDocument(Jsonb.Parse("{\"a\":1,\"b\":2}"), Jsonb.Parse((await StoredAsync("stored"))!)));
        Assert.Equal("{}", await StoredAsync("nulled"));
        Assert.Equal(0, (await FieldsAsync(db, nulled.Id)).Count);
    }

    [SkippableFact(DisplayName = "AC2 a single-table root's bag is read and written through the root and through each variant")]
    public async Task A_single_table_root_round_trips()
    {
        var db = Db;
        var kanban = new CustomKanban { Id = Guid.NewGuid(), Name = "k", Lanes = 3, Fields = All() };
        var list = new CustomChecklist { Id = Guid.NewGuid(), Name = "l", Items = 2, Fields = new CustomFields().Set("n", 1) };
        await CustomKanbanOrm.InsertAsync(db, kanban);
        await CustomBoardOrm.InsertAsync(db, list);

        AssertAll((await CustomKanbanOrm.GetAsync(db, kanban.Id))!.Fields);
        AssertAll(Assert.IsType<CustomKanban>(await CustomBoardOrm.GetAsync(db, kanban.Id)).Fields);
        Assert.Equal(1, Assert.IsType<CustomChecklist>(await CustomBoardOrm.GetAsync(db, list.Id)).Fields.Get<int>("n"));
        list.Fields = new CustomFields().Set("n", 2);
        await CustomBoardOrm.UpdateAsync(db, list);
        Assert.Equal(2, (await CustomBoardOrm.GetAsync(db, list.Id))!.Fields.Get<int>("n"));
        await CustomBoardOrm.Query(db).Where(b => b.Id == list.Id).SetCustomField(b => b.Fields, "m", 9).UpdateAsync();
        Assert.Equal(9, (await CustomBoardOrm.GetAsync(db, list.Id))!.Fields.Get<int>("m"));
    }

    [SkippableFact(DisplayName = "AC3 a really stored value of another kind or out of range is a CustomFieldException on Get, and a stored non-object column is refused on read")]
    public async Task A_stored_mismatch_is_one_documented_exception()
    {
        var db = Db;
        var doc = New("mismatch");
        await CustomDocOrm.InsertAsync(db, doc);
        await Engine.ScalarAsync("UPDATE it_custom_docs SET fields = '{\"n\":\"text\",\"big\":3000000000}' WHERE name = 'mismatch'");

        var fields = await FieldsAsync(db, doc.Id);

        var kind = Assert.Throws<CustomFieldException>(() => fields.Get<int>("n"));
        Assert.Equal(("n", "int", "string"), (kind.Field, kind.Expected, kind.Stored));
        var range = Assert.Throws<CustomFieldException>(() => fields.Get<int>("big"));
        Assert.Equal(("big", "int", "number"), (range.Field, range.Expected, range.Stored));
        Assert.False(fields.TryGet<int>("big", out _));
        Assert.Equal(3_000_000_000L, fields.Get<long>("big"));

        await Engine.ScalarAsync("UPDATE it_custom_docs SET fields = '[1,2]' WHERE name = 'mismatch'");
        var bad = await Assert.ThrowsAsync<CustomFieldException>(() => CustomDocOrm.GetAsync(db, doc.Id));
        Assert.Equal("array", bad.Stored);
    }

    [SkippableFact(DisplayName = "D7 a key another tool stored under a name outside the grammar is kept by a whole-entity write, and a stored JSON null is dropped by it")]
    public async Task Foreign_keys_survive_and_nulls_are_normalised()
    {
        var db = Db;
        var doc = New("foreign");
        await CustomDocOrm.InsertAsync(db, doc);
        await Engine.ScalarAsync("UPDATE it_custom_docs SET fields = '{\"my-key\":\"kept\",\"gone\":null,\"ok\":1}' WHERE name = 'foreign'");

        var read = (await CustomDocOrm.GetAsync(db, doc.Id))!;
        Assert.Equal(2, read.Fields.Count);
        Assert.False(read.Fields.Contains("gone"));
        read.Fields.Set("ok", 2);
        await CustomDocOrm.UpdateAsync(db, read);

        var stored = JsonLiteValue.Parse((await StoredAsync("foreign"))!);
        Assert.Equal("kept", stored["my-key"]!.GetString());
        Assert.Equal(2, stored["ok"]!.GetInt32());
        Assert.Null(stored["gone"]);
    }

    [SkippableFact(DisplayName = "AC4 SetCustomField changes one key in one UPDATE and a key another context committed in between survives; the other keys are untouched")]
    public async Task One_key_writes_keep_a_concurrently_committed_key()
    {
        var db = Db;
        var doc = New("one-key", new CustomFields().Set("a", 1).Set("keep", "x"));
        await CustomDocOrm.InsertAsync(db, doc);
        var stale = await FieldsAsync(db, doc.Id);
        await using var other = await Engine.OpenAsync();

        await CustomDocOrm.Query(other).Where(d => d.Id == doc.Id).SetCustomField(d => d.Fields, "b", 2).UpdateAsync();
        Assert.Equal(1, await CustomDocOrm.Query(db).Where(d => d.Id == doc.Id).SetCustomField(d => d.Fields, "a", 3).UpdateAsync());

        var read = await FieldsAsync(db, doc.Id);
        Assert.Equal((3, 2, "x"), (read.Get<int>("a"), read.Get<int>("b"), read.Get<string>("keep")));
        Assert.Equal(1, stale.Get<int>("a"));
        Assert.False(stale.Contains("b"));
        await CustomDocOrm.Query(other).Where(d => d.Id == doc.Id).RemoveCustomField(d => d.Fields, "keep").UpdateAsync();
        Assert.Equal(["a", "b"], (await FieldsAsync(db, doc.Id)).Names);
    }

    [SkippableFact(DisplayName = "O2 a whole-entity update replaces the stored bag, so a key set meanwhile by SetCustomField is overwritten (last writer wins)")]
    public async Task A_whole_entity_update_is_last_writer_wins()
    {
        var db = Db;
        var doc = New("lww", new CustomFields().Set("a", 1));
        await CustomDocOrm.InsertAsync(db, doc);
        var stale = (await CustomDocOrm.GetAsync(db, doc.Id))!;
        await CustomDocOrm.Query(db).Where(d => d.Id == doc.Id).SetCustomField(d => d.Fields, "b", 2).UpdateAsync();

        stale.Fields.Set("a", 5);
        await CustomDocOrm.UpdateAsync(db, stale);

        Assert.Equal(["a"], (await FieldsAsync(db, doc.Id)).Names);
    }

    [SkippableFact(DisplayName = "D8 with a [Version] a whole-entity update with a stale version is refused and writes nothing, and SetCustomField leaves the version as it is")]
    public async Task A_version_guards_the_whole_entity_update_and_SetCustomField_leaves_it_alone()
    {
        var db = Db;
        var doc = new CustomVersioned { Id = Guid.NewGuid(), Fields = new CustomFields().Set("a", 1) };
        await CustomVersionedOrm.InsertAsync(db, doc);
        Assert.Equal(1, doc.Version);
        var stale = (await CustomVersionedOrm.GetAsync(db, doc.Id))!;
        doc.Fields.Set("a", 2);
        await CustomVersionedOrm.UpdateAsync(db, doc);
        Assert.Equal(2, doc.Version);

        stale.Fields.Set("a", 99);
        await Assert.ThrowsAsync<OptimisticConcurrencyException>(() => CustomVersionedOrm.UpdateAsync(db, stale));

        var kept = (await CustomVersionedOrm.GetAsync(db, doc.Id))!;
        Assert.Equal(2, kept.Version);
        Assert.Equal(2, kept.Fields.Get<int>("a"));
        await CustomVersionedOrm.Query(db).Where(d => d.Id == doc.Id).SetCustomField(d => d.Fields, "b", 3).UpdateAsync();
        var after = (await CustomVersionedOrm.GetAsync(db, doc.Id))!;
        Assert.Equal(2, after.Version);
        Assert.Equal(3, after.Fields.Get<int>("b"));
        after.Fields.Set("a", 4);
        await CustomVersionedOrm.UpdateAsync(db, after);
        Assert.Equal(3, after.Version);
        Assert.Equal(3, (await CustomVersionedOrm.GetAsync(db, doc.Id))!.Version);
    }

    [SkippableFact(DisplayName = "AC4 every name the grammar allows works in SetCustomField and RemoveCustomField: upper case, underscore first and 63 characters; null removes; an absent key is a no-op")]
    public async Task Every_legal_name_works_in_the_one_key_writes()
    {
        var db = Db;
        var doc = New("names");
        await CustomDocOrm.InsertAsync(db, doc);
        var names = new[] { "a", "_", "Colour", "colour", "UPPER_9", "_9", "A" + new string('z', 62) };
        Query<CustomDoc> One() => CustomDocOrm.Query(db).Where(d => d.Id == doc.Id);

        foreach (var name in names) await One().SetCustomField(d => d.Fields, name, name.Length).UpdateAsync();

        var read = await FieldsAsync(db, doc.Id);
        Assert.Equal(names.Length, read.Count);
        foreach (var name in names) Assert.Equal(name.Length, read.Get<int>(name));
        await One().RemoveCustomField(d => d.Fields, "Colour").UpdateAsync();
        await One().SetCustomField<string>(d => d.Fields, "colour", null).UpdateAsync();
        await One().RemoveCustomField(d => d.Fields, "never_there").UpdateAsync();
        read = await FieldsAsync(db, doc.Id);
        Assert.False(read.Contains("Colour"));
        Assert.False(read.Contains("colour"));
        Assert.Equal(names.Length - 2, read.Count);
        Assert.Equal(1, read.Get<int>("a"));
        Assert.DoesNotContain("null", (await StoredAsync("names"))!, StringComparison.Ordinal);
    }

    [SkippableFact(DisplayName = "AC4 every value type set with SetCustomField reads back typed, and a value that looks like SQL is stored as text")]
    public async Task Every_value_type_works_in_SetCustomField()
    {
        var db = Db;
        var doc = New("typed");
        await CustomDocOrm.InsertAsync(db, doc);
        var hostile = "x'; DROP TABLE it_custom_docs; --";
        Query<CustomDoc> One() => CustomDocOrm.Query(db).Where(d => d.Id == doc.Id);

        await One().SetCustomField(d => d.Fields, "text", hostile).UpdateAsync();
        await One().SetCustomField(d => d.Fields, "flag", true).UpdateAsync();
        await One().SetCustomField(d => d.Fields, "small", -7).UpdateAsync();
        await One().SetCustomField(d => d.Fields, "big", 9_000_000_000L).UpdateAsync();
        await One().SetCustomField(d => d.Fields, "price", 1.50m).UpdateAsync();
        await One().SetCustomField(d => d.Fields, "ratio", 0.1d).UpdateAsync();
        await One().SetCustomField(d => d.Fields, "ident", Ident).UpdateAsync();
        await One().SetCustomField(d => d.Fields, "day", new DateOnly(2026, 2, 28)).UpdateAsync();
        await One().SetCustomField(d => d.Fields, "moment", Moment).UpdateAsync();
        await One().SetCustomField<IReadOnlyList<string>>(d => d.Fields, "tags", ["b", "a", "b"]).UpdateAsync();
        await One().SetCustomField(d => d.Fields, "any", JsonLiteValue.Parse("{\"x\":[1,2.50,null]}")).UpdateAsync();

        var read = await FieldsAsync(db, doc.Id);
        Assert.Equal(hostile, read.Get<string>("text"));
        read.Set("text", "a \"quoted\" é text");
        AssertAll(read);
        Assert.Equal(1, await Engine.ScalarAsync("SELECT count(*) FROM it_custom_docs WHERE name = 'typed'"));
    }

    [SkippableFact(DisplayName = "AC4 a bad name and an unsupported value are refused before any statement, so the row is untouched")]
    public async Task A_refused_call_changes_nothing()
    {
        var db = Db;
        var doc = New("refused", new CustomFields().Set("a", 1));
        await CustomDocOrm.InsertAsync(db, doc);
        var one = CustomDocOrm.Query(db).Where(d => d.Id == doc.Id);

        Assert.Throws<ArgumentException>(() => one.SetCustomField(d => d.Fields, "bad-name", 1));
        Assert.Throws<ArgumentException>(() => CustomDocOrm.Query(db).Where(d => d.Id == doc.Id).RemoveCustomField(d => d.Fields, "1a"));
        Assert.Throws<CustomFieldException>(() => SetAnything(CustomDocOrm.Query(db).Where(d => d.Id == doc.Id), 1.5f));

        Assert.Equal(["a"], (await FieldsAsync(db, doc.Id)).Names);
    }

    // A generic call site, which ORMLITE059 cannot see: the runtime refuses the type on its own.
    private static Query<CustomDoc> SetAnything<TValue>(Query<CustomDoc> query, TValue value) =>
        query.SetCustomField(d => d.Fields, "a", value);

    private static CustomSoft Soft(CustomFields fields) => new() { Id = Guid.NewGuid(), Fields = fields };

    private const string HistoryCount = "SELECT count(*) FROM row_history WHERE source_table = 'it_custom_soft'";

    [SkippableFact(DisplayName = "AC5 writing the same bag again in any key order records no history; one changed field is one recorded change that keeps the old document")]
    public async Task Row_history_follows_the_bag()
    {
        var db = Db;
        var soft = Soft(new CustomFields().Set("a", 1).Set("bb", "x").Set("c", true));
        await CustomSoftOrm.InsertAsync(db, soft);

        soft.Fields = new CustomFields().Set("c", true).Set("a", 1).Set("bb", "x");
        await CustomSoftOrm.UpdateAsync(db, soft);
        await CustomSoftOrm.Query(db).Where(s => s.Id == soft.Id).SetCustomField(s => s.Fields, "a", 1).UpdateAsync();
        await CustomSoftOrm.Query(db).Where(s => s.Id == soft.Id).Set(s => s.Fields, new CustomFields().Set("bb", "x").Set("c", true).Set("a", 1)).UpdateAsync();
        Assert.Equal(0, await Engine.ScalarAsync(HistoryCount));

        await CustomSoftOrm.Query(db).Where(s => s.Id == soft.Id).SetCustomField(s => s.Fields, "a", 2).UpdateAsync();
        Assert.Equal(1, await Engine.ScalarAsync(HistoryCount));
        var old = await Engine.TextAsync("SELECT old_values FROM row_history WHERE source_table = 'it_custom_soft'");
        Assert.Contains("extra", old, StringComparison.Ordinal);

        soft.Fields = new CustomFields().Set("a", 2).Set("bb", "x").Set("c", true).Set("d", 4);
        await CustomSoftOrm.UpdateAsync(db, soft);
        Assert.Equal(2, await Engine.ScalarAsync(HistoryCount));
    }
}

public sealed class SqliteCustomFieldRoundTripTests(SqliteEngine engine) : CustomFieldRoundTripTests<SqliteEngine>(engine)
{
    protected override string ExpectedType => "TEXT";

    protected override async Task<(string Type, bool NotNull, string? Default)> ColumnAsync(string table, string column)
    {
        await using var conn = Engine.Raw();
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT type, \"notnull\", dflt_value FROM pragma_table_info('" + table + "') WHERE name = '" + column + "'";
        await using var reader = await cmd.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        return (reader.GetString(0), reader.GetInt32(1) == 1, reader.IsDBNull(2) ? null : reader.GetString(2));
    }

    protected override async Task<bool> GuardsAgainstMalformedJsonAsync(string table, string column) =>
        (await Engine.TextAsync("SELECT sql FROM sqlite_master WHERE name = '" + table + "'"))!
            .Contains("json_valid(\"" + column + "\")", StringComparison.Ordinal);
}

public sealed class PostgresCustomFieldRoundTripTests(PostgresEngine engine) : CustomFieldRoundTripTests<PostgresEngine>(engine)
{
    protected override string ExpectedType => "jsonb";

    protected override async Task<(string Type, bool NotNull, string? Default)> ColumnAsync(string table, string column)
    {
        await using var conn = Engine.Raw();
        await conn.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT data_type, is_nullable, column_default FROM information_schema.columns WHERE table_name = '"
            + table + "' AND column_name = '" + column + "'";
        await using var reader = await cmd.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        return (reader.GetString(0), reader.GetString(1) == "NO", reader.IsDBNull(2) ? null : reader.GetString(2));
    }

    protected override async Task<bool> GuardsAgainstMalformedJsonAsync(string table, string column) =>
        await Engine.TextAsync("SELECT data_type FROM information_schema.columns WHERE table_name = '" + table
            + "' AND column_name = '" + column + "'") == "jsonb";
}
