using System.Runtime.InteropServices;

namespace Neemle.OrmLite.Sqlite;

/// <summary>
/// The ONE policy constant of the admitted file-identity profile: a 64-bit little-endian Linux process on glibc whose
/// architecture is in <see cref="AdmittedArchitectures"/> and whose approved directory is on a local ext4 mount.
/// Widening it to another architecture, libc or filesystem is a separately witnessed change of this file alone.
/// </summary>
internal static class SqliteShardProfile
{
    /// <summary>The filesystem type the approved directory, every database file and every sidecar must be on.</summary>
    internal const string Filesystem = "ext4";

    internal static readonly IReadOnlySet<Architecture> AdmittedArchitectures = new HashSet<Architecture>
    {
        Architecture.Arm64,
        // Admitted on the recorded W-x64 witness (docs/sharding.md, "The x64 receipt"): a genuine x86_64 Linux kernel
        // ran the file-identity checks of ShardProfileTests (Integration tier) green against the stat utility and the
        // raw mount table on an ext4 scratch.
        Architecture.X64,
    };

    internal static bool Admits(SqliteShardHost host) =>
        host.IsLinux && host.IsLittleEndian && host.Is64Bit && host.IsGlibc
        && AdmittedArchitectures.Contains(host.Architecture);
}
