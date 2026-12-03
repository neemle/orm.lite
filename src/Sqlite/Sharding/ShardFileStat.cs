namespace Neemle.OrmLite.Sqlite;

/// <summary>The metadata of one filesystem entry as the kernel reports it without following a link: the file type bits of
/// the mode, the link count, the inode, the device and the mount id.</summary>
internal sealed record ShardFileStat(
    ushort Mode, uint Links, ulong Inode, uint DeviceMajor, uint DeviceMinor, ulong MountId)
{
    private const ushort TypeMask = 0xF000;

    internal bool IsRegular => (Mode & TypeMask) == 0x8000;

    internal bool IsDirectory => (Mode & TypeMask) == 0x4000;

    /// <summary>The same entry: one device and one inode.</summary>
    internal bool SameEntry(ShardFileStat other) =>
        Inode == other.Inode && DeviceMajor == other.DeviceMajor && DeviceMinor == other.DeviceMinor;
}
