// What this file shows
//   Chapter 17e of the output: a JSON column read and written as a typed property. Nothing here names a database: the
//   same code and the same printed line on SQLite and on PostgreSQL.
//
// Library features exercised here
//   [JsonColumn] on a property of any type (here a record and a list): the column is the provider's JSON type (jsonb on
//       PostgreSQL, JSON text on SQLite), and the generated code reads and writes it through the static codec the
//       OrmLiteJsonCodec build property names (OrmLiteDemo.csproj names DemoJson below). The library holds no
//       serializer and uses no reflection: the codec is yours, here System.Text.Json with source-generated metadata. With
//       Neemle.JsonLite the binding is Neemle.JsonLite.JsonCodec, and listing Neemle.OrmLite.JsonColumnAttribute in its
//       JsonLiteRootAttributes generates the codec of every [JsonColumn] type (see docs/entities.md).
//   A typed value passed to Query().Set(...) is written through the same codec; Db.JsonKeyEquals filters on a key inside
//       the typed column like on a Jsonb one; a null list is SQL NULL.

using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using Neemle.OrmLite;
using Neemle.OrmLite.Generated;

namespace OrmLiteDemo;

public sealed record BoardLayout(string Theme, int Columns, IReadOnlyList<string> Lanes);

[Table("demo_boards")]
public sealed class Board
{
    [Key] public Guid Id { get; set; }

    public string Name { get; set; } = "";

    [JsonColumn] public BoardLayout Layout { get; set; } = new("light", 3, []);

    [JsonColumn] public List<string>? Watchers { get; set; }
}

// The codec the OrmLiteJsonCodec build property names: a static class with string Write<T>(T) and T Read<T>(string).
public static class DemoJson
{
    public static string Write<T>(T value) => JsonSerializer.Serialize(value, Info<T>());

    public static T Read<T>(string json) => JsonSerializer.Deserialize(json, Info<T>())!;

    private static JsonTypeInfo<T> Info<T>() => (JsonTypeInfo<T>)DemoJsonContext.Default.GetTypeInfo(typeof(T))!;
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(BoardLayout))]
[JsonSerializable(typeof(List<string>))]
internal sealed partial class DemoJsonContext : JsonSerializerContext;

internal static class JsonColumnChapter
{
    public static async Task<bool> RunAsync(OrmContext db)
    {
        var board = new Board
        {
            Id = Guid.NewGuid(), Name = "sprint", Layout = new BoardLayout("dark", 4, ["todo", "doing", "done"]),
        };
        await BoardOrm.InsertAsync(db, board);
        var read = await BoardOrm.GetAsync(db, board.Id);

        await BoardOrm.Query(db).Where(b => b.Id == board.Id)
            .Set(b => b.Layout, new BoardLayout("dark", 5, ["todo", "doing", "review", "done"])).UpdateAsync();
        var wide = await BoardOrm.Query(db)
            .Where(b => Db.JsonKeyEquals(b.Layout, "columns", "5", JsonValueOrder.Number)).ToListAsync();

        var lanes = string.Join("/", wide.SingleOrDefault()?.Layout.Lanes ?? []);
        Console.WriteLine($"17e. typed JSON column: read back '{read?.Layout.Theme}' with {read?.Layout.Lanes.Count} lanes, watchers {(read?.Watchers is null ? "null" : "set")}; after Set, columns = 5 matches {wide.Count} board with lanes {lanes}");
        return read is not null && read.Layout.Theme == "dark" && read.Layout.Columns == 4
            && read.Layout.Lanes.SequenceEqual(board.Layout.Lanes) && read.Watchers is null && wide.Count == 1 && lanes == "todo/doing/review/done";
    }
}
