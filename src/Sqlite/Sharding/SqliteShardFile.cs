namespace Neemle.OrmLite.Sqlite;

/// <summary>One slot's database file as admitted: its index, its absolute path and, once the file exists and has been
/// identified, the identity every later open is checked against. The path never leaves the adapter.</summary>
internal sealed class SqliteShardFile(int index, string path)
{
    internal int Index { get; } = index;

    internal string Path { get; } = path;

    internal string ShardId => ShardSnapshot.IdOf(Index);

    /// <summary>Null while the file does not exist yet.</summary>
    internal ShardFileStat? Identity { get; set; }
}
