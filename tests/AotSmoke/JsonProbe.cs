using Neemle.JsonLite;
using Neemle.OrmLite;
using Neemle.OrmLite.Generated;
using Neemle.OrmLite.Sqlite;

namespace AotSmoke;

// ORML-309: a record, a list, a dictionary, a nullable struct and a JsonLiteValue written and read through the built-in
// JSON codec in the AOT binary, on SQLite. The binary is published with IL2026 and IL3050 as errors, so a codec that
// needed reflection would not build; a [JsonColumn] type whose root registration is missing fails here at run time.
// ORML-310: the custom fields of the same entity ride the same probe: every value type of the bag, a one-key SetCustomField and
// RemoveCustomField, all without reflection. ORML-311: the query markers ride it too, Db.CustomField<T> as a filter and an
// order key of every comparison kind, Db.CustomFieldHas and Db.CustomFieldContains, over the SQLite functions orm_json_field and
// orm_json_instant, still without reflection. Program prints `aot json ok` when every value comes back as it went in and
// every query selects the rows it should.
internal static class JsonProbe
{
    internal static async Task<bool> RunAsync(string path)
    {
        SqliteProviderFactory.Register();
        await using var db = await OrmLite.OpenAsync(new OrmLiteOptions { Provider = "sqlite", Path = path, Pooling = false });
        await using (var connection = await db.DataSource.OpenConnectionAsync())
        await using (var command = connection.CreateCommand())
        {
            command.CommandText = """
                CREATE TABLE aot_json_docs (id INTEGER PRIMARY KEY, layout TEXT NOT NULL, tags TEXT NOT NULL,
                    counts TEXT NOT NULL, pin TEXT NULL, extra TEXT NULL, fields TEXT NOT NULL DEFAULT '{}' CHECK (json_valid(fields)));
                """;
            await command.ExecuteNonQueryAsync();
        }
        var doc = new AotJsonDoc
        {
            Id = 1,
            Layout = new AotLayout("dark", 3),
            Tags = ["a", "b"],
            Counts = new Dictionary<string, int> { ["x"] = 1, ["y"] = 2 },
            Pin = new AotPin(4, 5),
            Extra = JsonLiteValue.Parse("{\"k\":[1,2]}"),
            Fields = AllFields(),
        };
        await AotJsonDocOrm.InsertAsync(db, doc);
        await AotJsonDocOrm.InsertAsync(db, new AotJsonDoc { Id = 2 });
        var back = await AotJsonDocOrm.GetAsync(db, 1);
        var empty = await AotJsonDocOrm.GetAsync(db, 2);
        await AotJsonDocOrm.Query(db).Where(d => d.Id == 1).SetCustomField(d => d.Fields, "Count", 8).UpdateAsync();
        await AotJsonDocOrm.Query(db).Where(d => d.Id == 1).RemoveCustomField(d => d.Fields, "flag").UpdateAsync();
        var changed = (await AotJsonDocOrm.GetAsync(db, 1))!.Fields;
        return await QueriesAsync(db) && back is not null && FieldsComeBack(back.Fields) && empty!.Fields.Count == 0
            && changed.Get<int>("Count") == 8 && !changed.Contains("flag") && changed.Get<string>("text") == "t"
            && back is not null && back.Layout == new AotLayout("dark", 3) && back.Tags.SequenceEqual(["a", "b"])
            && back.Counts["y"] == 2 && back.Pin == new AotPin(4, 5) && back.Extra is not null
            && empty is { Pin: null, Extra: null } && empty.Tags.Count == 0;
    }

    private static async Task<bool> QueriesAsync(OrmContext db)
    {
        var cutoff = new DateTimeOffset(2026, 12, 3, 4, 0, 0, TimeSpan.Zero);
        var day = new DateOnly(2026, 2, 28);
        var count = 8;
        var counted = await AotJsonDocOrm.Query(db).Where(d => Db.CustomField<int>(d.Fields, "Count") == count).ToListAsync();
        var texts = await AotJsonDocOrm.Query(db).Where(d => Db.CustomField<string>(d.Fields, "text") != null && Db.CustomFieldHas(d.Fields, "text"))
            .OrderByDescending(d => Db.CustomField<long?>(d.Fields, "big")).ThenBy(d => d.Id).ToListAsync();
        var moments = await AotJsonDocOrm.Query(db).Where(d => Db.CustomField<DateTimeOffset>(d.Fields, "moment") > cutoff).ToListAsync();
        var ident = Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e");
        var typed = await AotJsonDocOrm.Query(db).Where(d => Db.CustomField<DateOnly?>(d.Fields, "day") >= day
            && Db.CustomField<Guid>(d.Fields, "ident") == ident && Db.CustomField<double>(d.Fields, "ratio") >= 0.5d).ToListAsync();
        var removed = await AotJsonDocOrm.Query(db).Where(d => Db.CustomField<bool>(d.Fields, "flag") == true).ToListAsync();
        var listed = await AotJsonDocOrm.Query(db).Where(d => Db.CustomFieldContains(d.Fields, "tags", "a") && !Db.CustomFieldContains(d.Fields, "tags", "z"))
            .ToListAsync();
        var absent = await AotJsonDocOrm.Query(db).Where(d => Db.CustomField<int?>(d.Fields, "Count") == null).ToListAsync();
        return counted.Select(d => d.Id).SequenceEqual([1]) && texts.Select(d => d.Id).SequenceEqual([1])
            && moments.Select(d => d.Id).SequenceEqual([1]) && typed.Select(d => d.Id).SequenceEqual([1]) && removed.Count == 0 && listed.Select(d => d.Id).SequenceEqual([1])
            && absent.Select(d => d.Id).SequenceEqual([2]);
    }

    private static CustomFields AllFields() => new CustomFields()
        .Set("text", "t").Set("flag", true).Set("small", -7).Set("big", 9_000_000_000L).Set("price", 1.50m).Set("ratio", 0.5d)
        .Set("ident", Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e")).Set("day", new DateOnly(2026, 2, 28))
        .Set("moment", new DateTimeOffset(2026, 12, 3, 10, 30, 15, TimeSpan.FromMinutes(330)))
        .Set<IReadOnlyList<string>>("tags", ["b", "a"]).Set("any", JsonLiteValue.Parse("{\"x\":[1,2.50]}"));

    private static bool FieldsComeBack(CustomFields f) =>
        f.Count == 11 && f.Get<string>("text") == "t" && f.Get<bool>("flag") && f.Get<int>("small") == -7
        && f.Get<long>("big") == 9_000_000_000L && f.Get<decimal>("price").ToString(System.Globalization.CultureInfo.InvariantCulture) == "1.50"
        && f.Get<double>("ratio") == 0.5d && f.Get<Guid>("ident") == Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e")
        && f.Get<DateOnly>("day") == new DateOnly(2026, 2, 28)
        && f.Get<DateTimeOffset>("moment").Offset == TimeSpan.FromMinutes(330)
        && f.Get<IReadOnlyList<string>>("tags").SequenceEqual(["b", "a"])
        && f.Get<JsonLiteValue>("any") == JsonLiteValue.Parse("{\"x\":[1,2.50]}");
}
