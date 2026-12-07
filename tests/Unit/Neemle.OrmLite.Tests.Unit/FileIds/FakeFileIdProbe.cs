using System.Collections.Concurrent;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.FileIds;

// A file system of names and ids kept in a dictionary: a name with an id is a file, a name without one does not exist.
// Two names with one id are two names of one file. Safe for the threads of the race rows.
internal sealed class FakeFileIdProbe : IFileIdProbe
{
    private readonly ConcurrentDictionary<string, FileId> _files = new(StringComparer.Ordinal);

    private readonly ConcurrentDictionary<string, int> _failures = new(StringComparer.Ordinal);

    private int _reads;

    internal Action<string>? OnRead { get; set; }

    internal int Reads => Volatile.Read(ref _reads);

    /// <summary>False makes the probe say that it can no longer tell files apart (a host with no read, a breaker that
    /// tripped).</summary>
    public bool Active { get; set; } = true;

    internal static FileId Id(ulong inode, ulong volume = 1) => new(volume, 0, inode);

    internal FakeFileIdProbe Put(string name, FileId id)
    {
        _files[name] = id;
        return this;
    }

    internal FakeFileIdProbe Remove(string name)
    {
        _files.TryRemove(name, out _);
        return this;
    }

    /// <summary>Makes the next read of the name fail once (a descriptor limit, an I/O error) although its file
    /// exists: the read gives no id, as a failed read does.</summary>
    internal FakeFileIdProbe FailNext(string name)
    {
        _failures.AddOrUpdate(name, 1, (_, pending) => pending + 1);
        return this;
    }

    public FileId? Read(string path)
    {
        Interlocked.Increment(ref _reads);
        OnRead?.Invoke(path);
        if (_failures.TryGetValue(path, out var pending) && pending > 0 && _failures.TryUpdate(path, pending - 1, pending))
            return null;
        return _files.TryGetValue(path, out var id) ? id : null;
    }
}
