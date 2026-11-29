namespace Neemle.OrmLite.Tests.Integration.Model;

// ORML-123 with ORML-159: a single-table family whose variant has [JsonColumn] members of its own, written and read
// through the codec the OrmLiteJsonCodec build property names, like a [JsonColumn] on any entity.
[SingleTable("it_workspaces", "kind")]
public abstract class Workspace
{
    [Key] public Guid Id { get; set; }

    public string Name { get; set; } = "";
}

[Variant("kanban")]
public sealed class KanbanWorkspace : Workspace
{
    [JsonColumn] public Preferences Layout { get; set; } = new("light", 1, []);

    [JsonColumn] public List<string>? Lanes { get; set; }
}

[Variant("list")]
public sealed class ListWorkspace : Workspace
{
    public int Items { get; set; }
}
