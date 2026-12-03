namespace Neemle.OrmLite.Sqlite;

/// <summary>The one place a shard file is created: exclusively (the call fails if anything, even a link, is already at
/// the path) and private to its owner. It is reached only from the explicit initialization step.</summary>
internal static class SqliteShardFiles
{
    internal static void CreateExclusively(SqliteShardFile file)
    {
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share
            = FileShare.None };
        // Admission has refused every host but Linux by now; the mode is the owner's alone.
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        try
        {
            using var created = new FileStream(file.Path, options);
        }
        catch (IOException)
        {
            throw new ShardingRefusedException(ShardingRefusalKind.UnsafeLocation, "create",
                "the file could not be created exclusively.", file.ShardId);
        }
    }
}
