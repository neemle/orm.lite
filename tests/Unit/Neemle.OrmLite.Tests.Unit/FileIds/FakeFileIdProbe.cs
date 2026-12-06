using System.Collections.Concurrent;
using Neemle.OrmLite.Sqlite;

namespace Neemle.OrmLite.Tests.Unit.FileIds;

// A file system of names and ids kept in a dictionary: a name with an id is a file, a name without one does not exist.
// Two names with one id are two names of one file. Safe for the threads of the race rows.
internal sealed class FakeFileIdProbe : IFileIdProbe
{
    private readonly ConcurrentDictionary<string, FileId> _files = new(StringComparer.Ordinal);

    private int _reads;

    internal Action<string>? OnRead { get; set; }

    internal int Reads => Volatile.Read(ref _reads);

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

    public FileId? Read(string path)
    {
        Interlocked.Increment(ref _reads);
        OnRead?.Invoke(path);
        return _files.TryGetValue(path, out var id) ? id : null;
    }
}
