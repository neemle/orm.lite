namespace Neemle.OrmLite.Sqlite;

/// <summary>
/// The choice of the file-id probe of this process. Linux with glibc on a little-endian CPU reads the id through
/// <c>statx</c>; every other host (musl, Bionic, BSD, a big-endian CPU) has no read yet and keeps the path key, which
/// does not recognise a hard link. The host facts are the ones the sharding admission already reads, and the library
/// is probed once, when the host is read.
/// </summary>
internal static class FileIdProbes
{
    /// <summary>The probe of this process, chosen once; its breaker is therefore process-wide.</summary>
    internal static IFileIdProbe Current { get; } = For(SqliteShardHost.Current());

    internal static IFileIdProbe For(SqliteShardHost host) =>
        host is { IsLinux: true, IsLittleEndian: true, IsGlibc: true }
            ? new LinuxFileIdProbe(SqliteStatx.Query)
            : NoFileIdProbe.Instance;
}
