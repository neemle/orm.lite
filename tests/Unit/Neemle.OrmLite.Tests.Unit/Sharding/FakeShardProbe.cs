using System.Runtime.InteropServices;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.Sharding;

// A kernel the test controls: entries by path, a mount table and a host. The admission policy runs on it unchanged, so
// every refusal is proven on any host, and the real kernel is only asked in the Integration tier.
internal sealed class FakeShardProbe : ISqliteShardProbe
{
    internal const ushort Directory = 0x4000 | 0x1ED;

    internal const ushort Regular = 0x8000 | 0x180;

    internal const ushort Link = 0xA000 | 0x1FF;

    internal Dictionary<string, ShardFileStat> Entries { get; } = [];

    internal List<string> Mounts { get; } = ["10 1 254:1 / /scratch rw - ext4 /dev/vda1 rw"];

    internal List<string> Statted { get; } = [];

    public SqliteShardHost Host { get; set; } = new(true, Architecture.Arm64, true, true, true);

    internal static FakeShardProbe With(params string[] files)
    {
        var probe = new FakeShardProbe();
        probe.Entries["/"] = Dir(1, 9);
        probe.Entries["/scratch"] = Dir(2, 10);
        var inode = 100UL;
        foreach (var file in files) probe.Entries[file] = Reg(inode++, 10);
        return probe;
    }

    internal static ShardFileStat Dir(ulong inode, ulong mount) => new(Directory, 2, inode, 254, 1, mount);

    internal static ShardFileStat Reg(ulong inode, ulong mount, uint links = 1) => new(Regular, links, inode, 254, 1,
        mount);

    public ShardFileStat? Stat(string path)
    {
        Statted.Add(path);
        return Entries.GetValueOrDefault(path);
    }

    public IReadOnlyList<string> MountInfo() => Mounts;
}
