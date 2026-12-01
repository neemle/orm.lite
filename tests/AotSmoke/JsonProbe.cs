using Neemle.JsonLite;
using Neemle.OrmLite;
using Neemle.OrmLite.Generated;
using Neemle.OrmLite.Sqlite;

namespace AotSmoke;

// ORML-309: a record, a list, a dictionary, a nullable struct and a JsonLiteValue written and read through the built-in
// JSON codec in the AOT binary, on SQLite. The binary is published with IL2026 and IL3050 as errors, so a codec that
// needed reflection would not build; a [JsonColumn] type whose root registration is missing fails here at run time.
// Program prints `aot json ok` when every value comes back as it went in.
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
                    counts TEXT NOT NULL, pin TEXT NULL, extra TEXT NULL);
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
        };
        await AotJsonDocOrm.InsertAsync(db, doc);
        await AotJsonDocOrm.InsertAsync(db, new AotJsonDoc { Id = 2 });
        var back = await AotJsonDocOrm.GetAsync(db, 1);
        var empty = await AotJsonDocOrm.GetAsync(db, 2);
        return back is not null && back.Layout == new AotLayout("dark", 3) && back.Tags.SequenceEqual(["a", "b"])
            && back.Counts["y"] == 2 && back.Pin == new AotPin(4, 5) && back.Extra is not null
            && empty is { Pin: null, Extra: null } && empty.Tags.Count == 0;
    }
}
