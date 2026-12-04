using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace Neemle.OrmLite.Sqlite;

/// <summary>
/// Metadata-only <c>statx</c> of glibc through source-generated interop (no marshalling stub is emitted at run time, so
/// it is trim and NativeAOT safe). The buffer is the fixed 256-byte Linux UAPI layout, the same on every architecture:
/// mask at 0, link count at 16, mode at 28, inode at 32, device major and minor at 136 and 140, mount id at 144. The
/// path is never followed through a final link (<c>AT_SYMLINK_NOFOLLOW</c>), and no file is opened. These primitives do
/// not look at the admission policy: they run on any Linux host.
/// </summary>
internal static unsafe partial class SqliteStatx
{
    internal const int Length = 256;

    private const int AtFdcwd = -100;

    private const int AtSymlinkNofollow = 0x100;

    // STATX_BASIC_STATS plus STATX_MNT_ID; a kernel before 5.8 does not know the second bit and so does not return it.
    private const uint Requested = 0x7ff | 0x1000;

    // The fields the admission relies on: type, link count, inode and mount id.
    private const uint Required = 0x1 | 0x4 | 0x100 | 0x1000;

    [LibraryImport("libc.so.6", EntryPoint = "statx", StringMarshalling = StringMarshalling.Utf8, SetLastError = true)]
    private static partial int Native(int dirfd, string path, int flags, uint mask, byte* buffer);

    internal static ShardFileStat? Stat(string path)
    {
        var buffer = stackalloc byte[Length];
        new Span<byte>(buffer, Length).Clear();
        if (Native(AtFdcwd, path, AtSymlinkNofollow, Requested, buffer) == 0)
            return Decode(new ReadOnlySpan<byte>(buffer, Length));
        var errno = Marshal.GetLastPInvokeError();
        return errno == 2 ? null : throw new IOException("the entry could not be inspected (errno " + errno + ").");
    }

    /// <summary>Reads the fields of a statx buffer; a buffer whose kernel mask lacks a required field is refused, never
    /// guessed.</summary>
    internal static ShardFileStat Decode(ReadOnlySpan<byte> raw)
    {
        if (raw.Length < Length) throw new NotSupportedException("the statx buffer is shorter than the fixed layout.");
        var mask = BinaryPrimitives.ReadUInt32LittleEndian(raw);
        if ((mask & Required) != Required)
            throw new NotSupportedException("the kernel did not return the type, link count, inode and mount id.");
        return new ShardFileStat(
            BinaryPrimitives.ReadUInt16LittleEndian(raw[28..]), BinaryPrimitives.ReadUInt32LittleEndian(raw[16..]),
            BinaryPrimitives.ReadUInt64LittleEndian(raw[32..]), BinaryPrimitives.ReadUInt32LittleEndian(raw[136..]),
            BinaryPrimitives.ReadUInt32LittleEndian(raw[140..]), BinaryPrimitives.ReadUInt64LittleEndian(raw[144..]));
    }
}
