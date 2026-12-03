namespace Neemle.OrmLite.Sqlite;

/// <summary>The shape rules for the locations of a layout, applied before any filesystem call: an absolute, normalised
/// approved directory, and per slot a plain file path directly inside it that is not a sidecar name of any other file.</summary>
internal static class SqliteShardPaths
{
    internal static readonly string[] Sidecars = ["-wal", "-shm", "-journal"];

    internal static string Directory(string approved)
    {
        var plain = approved.Length > 1 ? approved.TrimEnd('/') : approved;
        var normalised = !plain.Contains('\0') && plain.StartsWith('/') && Path.GetFullPath(plain) == plain;
        return normalised ? plain : throw Unsafe("the approved directory is not an absolute, normalised path.", null);
    }

    internal static SqliteShardFile File(ShardLocation location, string directory)
    {
        var id = ShardSnapshot.IdOf(location.Index);
        if (location.Url is not null || location.ConnectionString is not null)
            throw Unsafe("only a plain file path is admitted as a slot location.", id);
        var path = location.Path;
        if (string.IsNullOrEmpty(path) || path.Contains('\0') || Path.GetDirectoryName(path) != directory)
            throw Unsafe("the file is not directly inside the approved directory.", id);
        var name = Path.GetFileName(path);
        if (name.Length == 0 || Sidecars.Any(name.EndsWith))
            throw Unsafe("the file name is empty or is a sidecar name.", id);
        return new SqliteShardFile(location.Index, path);
    }

    /// <summary>No two slots share a name or a sidecar: slot B's name may not be slot A's name plus a sidecar suffix.</summary>
    internal static void RefuseOverlaps(IReadOnlyList<SqliteShardFile> files)
    {
        var names = files.Select(f => Path.GetFileName(f.Path)).ToList();
        foreach (var file in files)
        {
            var name = Path.GetFileName(file.Path);
            var clash = names.Count(n => n == name) > 1 || names.Any(n => Sidecars.Any(s => n == name + s));
            if (clash) throw Unsafe("two slots share a file name or a sidecar name.", file.ShardId);
        }
    }

    private static ShardingRefusedException Unsafe(string reason, string? id) =>
        new(ShardingRefusalKind.UnsafeLocation, "admission", reason, id);
}
