namespace Neemle.OrmLite.Tests;

internal static class KeyFileScan
{
    private static readonly string[] SkippedFolders = ["bin", "obj", ".git"];

    private static readonly EnumerationOptions AnyCase = new()
    {
        MatchCasing = MatchCasing.CaseInsensitive,
        AttributesToSkip = FileAttributes.None,
    };

    internal static IEnumerable<string> KeyFiles(string folder)
    {
        foreach (var file in Directory.EnumerateFiles(folder, "*.snk", AnyCase)) yield return file;
        foreach (var child in Directory.EnumerateDirectories(folder))
            if (!SkippedFolders.Contains(Path.GetFileName(child), StringComparer.Ordinal))
                foreach (var file in KeyFiles(child)) yield return file;
    }
}
