using System.Runtime.InteropServices;

namespace Neemle.OrmLite.Sqlite;

/// <summary>What the policy needs to know about the process: operating system, architecture, byte order, pointer width
/// and whether the C library is glibc. Read from the runtime, never from a path.</summary>
internal sealed record SqliteShardHost(
    bool IsLinux, Architecture Architecture, bool IsLittleEndian, bool Is64Bit, bool IsGlibc)
{
    internal static SqliteShardHost Current() => new(
        OperatingSystem.IsLinux(), RuntimeInformation.ProcessArchitecture, BitConverter.IsLittleEndian,
        Environment.Is64BitProcess, OperatingSystem.IsLinux() && NativeLibrary.TryLoad("libc.so.6", out _));
}
