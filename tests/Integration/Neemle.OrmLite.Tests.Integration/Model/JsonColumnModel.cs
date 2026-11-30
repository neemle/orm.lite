using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace Neemle.OrmLite.Tests.Integration.Model;

// ORML-159: typed JSON columns read and written through the codec the OrmLiteJsonCodec build property names.
public sealed record Preferences(string Theme, int Size, IReadOnlyList<string> Tags);

public readonly record struct Origin(int X, int Y);

[Table("it_settings")]
public sealed class Setting
{
    [Key] public Guid Id { get; set; }

    public string Name { get; set; } = "";

    [JsonColumn] public Preferences Prefs { get; set; } = new("light", 1, []);

    [JsonColumn] public List<string>? Labels { get; set; }

    [JsonColumn] public Origin? Pin { get; set; }

    [JsonColumn] public Origin Anchor { get; set; }
}

[Table("it_soft_settings")]
[SoftDelete(Tenant = SoftDeleteAttribute.Platform)]
public sealed class SoftSetting
{
    [Key] public Guid Id { get; set; }

    [JsonColumn] public Preferences Prefs { get; set; } = new("light", 1, []);

    public DateTime? DeletedAt { get; set; }
}

/// <summary>The codec the integration tier binds: System.Text.Json through its source-generated metadata.</summary>
public static class ModelJsonCodec
{
    public static string Write<T>(T value) => JsonSerializer.Serialize(value, Info<T>());

    public static T Read<T>(string json) => JsonSerializer.Deserialize(json, Info<T>())!;

    private static JsonTypeInfo<T> Info<T>() => (JsonTypeInfo<T>)ModelJson.Default.GetTypeInfo(typeof(T))!;
}

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(Preferences))]
[JsonSerializable(typeof(List<string>))]
[JsonSerializable(typeof(Origin))]
internal sealed partial class ModelJson : JsonSerializerContext;
