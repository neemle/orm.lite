using Neemle.OrmLite;

namespace PackConsumer;

public sealed record ProbeLayout(string Theme, int Columns);

[AttributeUsage(AttributeTargets.Property)]
public sealed class OwnRootAttribute : Attribute { }

public sealed record ProbeOwn(int N);

public sealed class ProbeOwnHolder
{
    [OwnRoot] public ProbeOwn? Value { get; set; }
}

[Table("probe_boards")]
public sealed class ProbeBoard
{
    [Key] public Guid Id { get; set; }

    [JsonColumn] public ProbeLayout Layout { get; set; } = new("light", 1);

    [JsonColumn] public List<string>? Tags { get; set; }
}
