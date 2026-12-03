namespace Neemle.OrmLite.Sqlite;

/// <summary>The real probe: <c>statx</c> and <c>/proc/self/mountinfo</c>. It is only ever called after the policy has
/// admitted the host, so it runs on Linux alone.</summary>
internal sealed class LinuxShardProbe : ISqliteShardProbe
{
    internal static readonly LinuxShardProbe Instance = new();

    public SqliteShardHost Host { get; } = SqliteShardHost.Current();

    public ShardFileStat? Stat(string path) => SqliteStatx.Stat(path);

    public IReadOnlyList<string> MountInfo()
    {
        try
        {
            return File.ReadAllLines("/proc/self/mountinfo");
        }
        catch (IOException)
        {
            throw new NotSupportedException("the process mount table cannot be read.");
        }
    }
}
