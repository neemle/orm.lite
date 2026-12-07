namespace Neemle.OrmLite.Sqlite;

/// <summary>
/// The file id of a path on Linux: device and inode from one metadata-only <c>statx</c> (<see cref="SqliteStatx"/>).
/// The native call is injected, so every failure kind is driven in a test without patching the kernel. A failure that
/// is the same for every path (the library or the entry point is missing, the kernel has no <c>statx</c>) switches the
/// probe off for the rest of the process (the breaker): every later read is null and no later call is made. A failure
/// of one path (no such file, no permission, a loop, a name too long, a kernel that did not report the type or the
/// inode) answers null for that path only.
/// </summary>
internal sealed class LinuxFileIdProbe(LinuxFileIdProbe.Call call) : IFileIdProbe
{
    /// <summary>One statx call: 0 when it filled the buffer, else the errno.</summary>
    internal delegate int Call(string path, Span<byte> buffer);

    // ENOSYS in the Linux errno table: the kernel has no such system call, so every later call fails the same way.
    private const int NoSystemCall = 38;

    private volatile bool _tripped;

    /// <summary>Whether a structural failure switched the probe off.</summary>
    internal bool Tripped => _tripped;

    public bool Active => !_tripped;

    public FileId? Read(string path)
    {
        if (_tripped) return null;
        Span<byte> raw = stackalloc byte[SqliteStatx.Length];
        raw.Clear();
        int errno;
        try
        {
            errno = call(path, raw);
        }
        catch (Exception missing) when (missing is DllNotFoundException or EntryPointNotFoundException)
        {
            _tripped = true;
            return null;
        }
        if (errno == NoSystemCall) _tripped = true;
        return errno == 0 ? SqliteStatx.DecodeId(raw) : null;
    }
}
