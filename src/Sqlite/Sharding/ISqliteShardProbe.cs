namespace Neemle.OrmLite.Sqlite;

/// <summary>
/// The seam between the admission policy and the kernel. The real probe asks Linux (<c>statx</c> without following a
/// link, and the process mount table); a test supplies fixed answers, so the policy is exercised on any host and the real
/// answers are exercised only on a Linux ext4 directory.
/// </summary>
internal interface ISqliteShardProbe
{
    SqliteShardHost Host { get; }

    /// <summary>The entry's metadata without following a link, or null when the path does not exist. Any other failure
    /// (permission, a non-directory component, a loop) throws <see cref="IOException"/>.</summary>
    ShardFileStat? Stat(string path);

    /// <summary>The lines of the process mount table.</summary>
    IReadOnlyList<string> MountInfo();
}
