namespace Neemle.OrmLite.Tests.Integration.Model;

// ORML-159, ORML-309: typed JSON columns read and written through the built-in Neemle.JsonLite codec, with nothing bound.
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

public sealed class Profile
{
    public string Name { get; set; } = "";

    public int Level { get; set; }
}

/// <summary>One property of each shape the built-in codec is promised for, each also nullable (ORML-309 AC1).</summary>
[Table("it_json_shapes")]
public sealed class JsonShape
{
    [Key] public Guid Id { get; set; }

    public string Name { get; set; } = "";

    [JsonColumn] public Preferences Record { get; set; } = new("light", 1, []);

    [JsonColumn] public Preferences? RecordOrNull { get; set; }

    [JsonColumn] public Profile Owner { get; set; } = new();

    [JsonColumn] public Profile? OwnerOrNull { get; set; }

    [JsonColumn] public Origin Point { get; set; }

    [JsonColumn] public Origin? PointOrNull { get; set; }

    [JsonColumn] public List<string> Strings { get; set; } = [];

    [JsonColumn] public List<string>? StringsOrNull { get; set; }

    [JsonColumn] public Dictionary<string, int> Counts { get; set; } = [];

    [JsonColumn] public Dictionary<string, int>? CountsOrNull { get; set; }

    [JsonColumn] public Neemle.JsonLite.JsonLiteValue Value { get; set; } = Neemle.JsonLite.JsonLiteValue.Null;

    [JsonColumn] public Neemle.JsonLite.JsonLiteValue? ValueOrNull { get; set; }
}
