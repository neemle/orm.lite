namespace Neemle.OrmLite.Sqlite;

/// <summary>
/// The file id of a path on macOS: the file system id and the file id of one <c>getattrlist</c> (<see cref="MacFileApi"/>,
/// <see cref="MacAttrBuffer"/>). The native call is injected, so every failure kind is driven in a test on any host.
/// A failure that is the same for every path switches the probe off for the rest of the process (the breaker): the
/// library or the entry point is missing, or a successful reply that is not laid out as the decoder knows. An errno is
/// a failure of one path, and so is a reply that says the volume does not report the file system id or the file id.
/// </summary>
internal sealed class MacFileIdProbe(MacFileIdProbe.Call call) : IFileIdProbe
{
    /// <summary>One getattrlist: 0 when it filled the buffer, else the errno.</summary>
    internal delegate int Call(string path, Span<byte> buffer);

    private volatile bool _tripped;

    /// <summary>Whether a structural failure switched the probe off.</summary>
    internal bool Tripped => _tripped;

    public bool Active => !_tripped;

    public FileId? Read(string path)
    {
        if (_tripped) return null;
        Span<byte> raw = stackalloc byte[MacAttrBuffer.Length];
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
        if (errno != 0) return null;
        var reply = MacAttrBuffer.Decode(raw, out var id);
        if (reply == MacAttrReply.Unexpected) _tripped = true;
        return reply == MacAttrReply.Id ? id : null;
    }
}
