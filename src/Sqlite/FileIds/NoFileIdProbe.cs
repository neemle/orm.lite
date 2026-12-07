namespace Neemle.OrmLite.Sqlite;

/// <summary>The probe of a host that has no file-id read (or whose read was switched off): every path keeps its path
/// key, as before the registry existed.</summary>
internal sealed class NoFileIdProbe : IFileIdProbe
{
    internal static readonly NoFileIdProbe Instance = new();

    public FileId? Read(string path) => null;

    public bool Active => false;
}
