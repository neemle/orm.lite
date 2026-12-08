namespace Neemle.OrmLite.Sqlite;

/// <summary>
/// The file id of a path on Windows: the volume serial number and the 128-bit file identifier of one zero-access open
/// (<see cref="WindowsFileApi"/>, <see cref="WindowsFileIdInfo"/>). The native call is injected, so every failure kind
/// is driven in a test on any host. Only a failure that is the same for every path switches the probe off for the rest
/// of the process (the breaker): the library or the entry point is missing. A Win32 error is a failure of one path
/// (no file, no access, a sharing violation, a name too long, a path of a kind the information class does not take),
/// and a reply the decoder refuses is the same: none of these says that the next path fails too. The documentation of
/// GetFileInformationByHandleEx names no error for an unsupported information class (Windows before 8 and Server 2012
/// have none), so none is tied to the breaker; such a host answers null for every path at the cost of one failed call
/// each.
/// </summary>
internal sealed class WindowsFileIdProbe(WindowsFileIdProbe.Call call) : IFileIdProbe
{
    /// <summary>One file-id query: 0 when it filled the buffer, else the Win32 error.</summary>
    internal delegate int Call(string path, Span<byte> buffer);

    private volatile bool _tripped;

    /// <summary>Whether a structural failure switched the probe off.</summary>
    internal bool Tripped => _tripped;

    public bool Active => !_tripped;

    public FileId? Read(string path)
    {
        if (_tripped) return null;
        Span<byte> raw = stackalloc byte[WindowsFileIdInfo.Length];
        raw.Clear();
        int error;
        try
        {
            error = call(path, raw);
        }
        catch (Exception missing) when (missing is DllNotFoundException or EntryPointNotFoundException)
        {
            _tripped = true;
            return null;
        }
        return error == 0 ? WindowsFileIdInfo.Decode(raw) : null;
    }
}
