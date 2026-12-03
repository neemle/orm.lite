using Neemle.JsonLite;
using Neemle.OrmLite;

namespace AotSmoke;

internal sealed record AotLayout(string Theme, int Lanes);

internal readonly record struct AotPin(int X, int Y);

// ORML-309: [JsonColumn] properties of every kind the built-in codec is promised for, with nothing bound.
[Table("aot_json_docs", Managed = false)]
internal sealed class AotJsonDoc
{
    [Key] public int Id { get; set; }
    [JsonColumn] public AotLayout Layout { get; set; } = new("light", 1);
    [JsonColumn] public List<string> Tags { get; set; } = [];
    [JsonColumn] public Dictionary<string, int> Counts { get; set; } = [];
    [JsonColumn] public AotPin? Pin { get; set; }
    [JsonColumn] public JsonLiteValue? Extra { get; set; }
    // ORML-310: the hidden JSON column of custom fields, read and written through the bag with no codec of the entity's own.
    public CustomFields Fields { get; set; } = new();
}
