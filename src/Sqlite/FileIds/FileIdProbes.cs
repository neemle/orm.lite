namespace Neemle.OrmLite.Sqlite;

/// <summary>
/// The choice of the file-id probe of this process. Windows reads the id through a zero-access open and
/// <c>GetFileInformationByHandleEx</c>, macOS (a little-endian CPU) through <c>getattrlist</c>, and Linux with glibc on
/// a little-endian CPU through <c>statx</c>; every other host (musl, Bionic, BSD, a big-endian CPU) has no read and
/// keeps the path key, which does not recognise a hard link. Only the Linux read is exercised in CI; the Windows and
/// macOS reads are implemented from the platform documentation. The Linux facts are the ones the sharding admission
/// already reads, and its library is probed once, when the host is read.
/// </summary>
internal static class FileIdProbes
{
    /// <summary>The probe of this process, chosen once; its breaker is therefore process-wide.</summary>
    internal static IFileIdProbe Current { get; } =
        For(SqliteShardHost.Current(), OperatingSystem.IsWindows(), OperatingSystem.IsMacOS());

    /// <summary>The probe of a host: <paramref name="windows"/> and <paramref name="macOs"/> say which of those the
    /// process runs on (they are flags, not guards of the platform attribute, so a test can choose every arm on any
    /// host; the real calls are made only by a probe that was chosen for the host it runs on).</summary>
    internal static IFileIdProbe For(SqliteShardHost host, bool windows = false, bool macOs = false)
    {
        if (windows) return new WindowsFileIdProbe(WindowsFileApi.Query);
        if (macOs) return host.IsLittleEndian ? new MacFileIdProbe(MacFileApi.Query) : NoFileIdProbe.Instance;
        return host is { IsLinux: true, IsLittleEndian: true, IsGlibc: true }
            ? new LinuxFileIdProbe(SqliteStatx.Query)
            : NoFileIdProbe.Instance;
    }
}
