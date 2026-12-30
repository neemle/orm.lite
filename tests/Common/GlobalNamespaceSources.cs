namespace Neemle.OrmLite.Tests;

internal static class GlobalNamespaceSources
{
    internal const string Usings = "using System; using System.Collections.Generic; using Neemle.OrmLite;\n";

    internal const string GlobalEntities = @"
public enum Shade { Light, Dark }

[Table(""gardens"")]
public class Garden
{
    [Key] public Guid Id { get; set; }
    public string Name { get; set; } = """";
    public Shade Shade { get; set; }
    public List<Bed> Beds { get; set; } = new();
}

[Table(""beds"")]
public class Bed
{
    [Key] public Guid Id { get; set; }
    public Guid GardenId { get; set; }
    public int Size { get; set; }
    public Garden? Garden { get; set; }
}
";
}
