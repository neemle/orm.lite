using Neemle.OrmLite;

namespace OrmLiteDemo;

[Table("demo_writers", Managed = false)]
[RelationLoadLimits(MaxDepth = 8, MaxPaths = 32, MaxNodes = 64, MaxRoots = 100,
    MaxRelatedRows = 1000, MaxStatements = 64)]
public sealed class DemoWriter
{
    [Key] public Guid Id { get; set; }
    public string Name { get; set; } = "";

    [Reference(nameof(DemoNovel.WriterId))]
    [RelationLoad(RelationLoadMode.Eager)]
    public List<DemoNovel> Novels { get; set; } = [];
}
