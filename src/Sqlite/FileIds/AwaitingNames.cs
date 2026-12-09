namespace Neemle.OrmLite.Sqlite;

/// <summary>
/// The bounded first-in-first-out list of the names that were keyed before their file existed (ORML-446). A name waits
/// here until a read finds its file; when the list is full the oldest name is dropped (it then behaves as a name that
/// was never listed: the registry will not pair it with a later alias). The lock guards the list only: it is never held
/// across a file-system call, which belongs to the caller, and a caller works on a snapshot.
/// </summary>
internal sealed class AwaitingNames(int capacity)
{
    private readonly List<string> _names = [];

    private readonly Lock _lock = new();

    internal int Count
    {
        get
        {
            lock (_lock) return _names.Count;
        }
    }

    internal bool Contains(string name)
    {
        lock (_lock) return _names.Contains(name, StringComparer.Ordinal);
    }

    /// <summary>Lists the name as the newest (a name already listed keeps its place); the oldest is dropped at the
    /// capacity.</summary>
    internal void Add(string name)
    {
        lock (_lock)
        {
            if (_names.Contains(name, StringComparer.Ordinal)) return;
            if (_names.Count == capacity) _names.RemoveAt(0);
            _names.Add(name);
        }
    }

    internal void Remove(string name)
    {
        lock (_lock) _names.Remove(name);
    }

    /// <summary>The names, oldest first, as a copy the caller may read without the lock.</summary>
    internal string[] Snapshot()
    {
        lock (_lock) return [.. _names];
    }
}
