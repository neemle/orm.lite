using Neemle.OrmLite;

namespace OrmLiteDemo;

[Table("demo_novels", Managed = false)]
[RelationLoadLimits(MaxDepth = 8, MaxPaths = 32, MaxNodes = 64, MaxRoots = 100,
    MaxRelatedRows = 1000, MaxStatements = 64)]
public sealed class DemoNovel
{
    [Key] public Guid Id { get; set; }
    public Guid WriterId { get; set; }

    [Reference(nameof(WriterId))]
    [RelationLoad(RelationLoadMode.Lazy)]
    public DemoWriter? Writer { get; set; }
}
