using System.Globalization;

namespace Neemle.OrmLite.Sqlite;

/// <summary>Reads the filesystem type of one mount id out of the lines of the process mount table
/// (<c>id parent major:minor root mount options [optional] - type source options</c>).</summary>
internal static class SqliteMountTable
{
    /// <summary>The type of the mount with this id, or null when no line carries it or a line is malformed.</summary>
    internal static string? TypeOf(IEnumerable<string> lines, ulong mountId)
    {
        foreach (var line in lines)
        {
            var fields = line.Split(' ');
            var dash = Array.IndexOf(fields, "-");
            if (dash < 6 || dash + 1 >= fields.Length) continue;
            if (!ulong.TryParse(fields[0], NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id
                != mountId)
                continue;
            return fields[dash + 1];
        }
        return null;
    }
}
