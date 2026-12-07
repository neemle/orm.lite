using System.Collections.Concurrent;

namespace Neemle.OrmLite.Sqlite;

/// <summary>
/// The registry that groups the names of one database file under one gate key (ORML-446). The key stays a canonical
/// path; a file id never becomes the key, it only decides which earlier name a later name takes as its own. The first
/// name seen for a file is its representative and every later name of the same file settles to the representative's
/// path. A name whose file does not exist is keyed by its own path, byte for byte as before, and waits in a bounded
/// list until a read finds its file; the key of one data source is fixed at its first use and never changes, so a gate
/// that is live is never re-keyed.
///
/// A representative is trusted only after it has been read again in the same call, so an inode number that a deleted
/// file left to another file never merges two files; a representative that no longer reaches the file is replaced
/// against the exact stale value and later swept. No file-system call is made under a lock, and two threads that settle
/// the first use of one file agree on one representative. The cost of a first use is paid again at every first use, as
/// there is no cache of a name's answer: a name whose file does not exist is read once; a name whose file exists is read
/// once, then each waiting name once (at most <see cref="MaxAwaiting"/>) and, when that name's file already has a
/// representative, that representative once more, then the representative of the name's own file once if it is another
/// name: at most 2 x <see cref="MaxAwaiting"/> + 2 reads. The call that adds the <see cref="SweepMinimum"/>th
/// representative also sweeps and reads every representative once. A read is one metadata call that opens no file on
/// Linux and macOS and, on Windows, a zero-access open, one query and a close.
///
/// Residuals, by name: R1 two names that were both keyed before the file existed never converge for those data
/// sources (only for later ones); R2 when the representative is replaced by another file while an alias still reaches
/// the old one, the data sources already keyed keep the representative and a later first use on the alias gets the
/// alias, so two data sources of one name can hold two keys; R3 a name dropped from a full waiting list behaves as R1;
/// R4 the file can change between two reads; R5 an inode number is not unique among live files on some network and
/// exotic file systems, which merges two files and costs a wait, never data; R6 a read that fails is no id for that
/// call, whatever the reason (a descriptor limit, an I/O error, a changed permission, a deleted file): a name whose own
/// read fails keeps its path key and waits, and a representative whose re-read fails is taken as replaced, so the next
/// name of that file takes its own name as the key and the data sources keyed before and after hold two keys for one
/// file for life; the cost is a missed merge, which is the behaviour before ORML-446, never data, and no gate that is
/// live loses its key.
/// The registry holds one entry for each distinct file that was keyed in the process (a stale entry goes at a sweep);
/// it has no other cap.
/// </summary>
internal sealed class SqliteFileIds(IFileIdProbe probe)
{
    /// <summary>The capacity of the list of names waiting for their file.</summary>
    internal const int MaxAwaiting = 256;

    /// <summary>The number of representatives from which the registry sweeps stale ones on its own.</summary>
    internal const int SweepMinimum = 256;

    private readonly ConcurrentDictionary<FileId, string> _representatives = new();

    private readonly AwaitingNames _awaiting = new(MaxAwaiting);

    // The representatives as counted by the adds and the removals (the map's own Count takes every lock), the size at
    // which the next automatic sweep runs and its single-flight flag: the arithmetic of GateRegistry (ORML-413), whose
    // values are weak references and so cannot be shared with this map.
    private int _size;

    private int _threshold = SweepMinimum;

    private int _sweeping;

    /// <summary>The registry of this process, over the file-id probe of the host.</summary>
    internal static SqliteFileIds Default { get; } = new(FileIdProbes.Current);

    internal int Count => _representatives.Count;

    internal int Awaiting => _awaiting.Count;

    internal bool IsAwaiting(string name) => _awaiting.Contains(name);

    /// <summary>
    /// The key of a database file name: the name itself for a file that does not exist (it then waits) or whose id
    /// cannot be read, else the representative of the file, which is this name when no earlier name reaches the file.
    /// Calling it again for one name gives the one answer as long as the files stay as they are: a name that did not
    /// exist then settles to the representative of its file, and R2 and R6 (see the summary) are the cases in which a
    /// later call differs, which is why a data source keeps the first answer. It never throws.
    /// </summary>
    internal string Settle(string name)
    {
        if (probe.Read(name) is not { } id)
        {
            // A name that no read can ever find (a host with no file-id read, a probe that was switched off) is not
            // listed: it would only fill the list and be read again at every first use.
            if (probe.Active) _awaiting.Add(name);
            return name;
        }
        Resolve();
        return Represent(id, name);
    }

    /// <summary>Removes the representatives whose name no longer reaches their file, and returns how many.</summary>
    internal int Sweep()
    {
        var removed = 0;
        var pairs = (ICollection<KeyValuePair<FileId, string>>)_representatives;
        foreach (var pair in _representatives)
            if (!Reaches(pair.Value, pair.Key) && pairs.Remove(pair)) removed++;
        Interlocked.Add(ref _size, -removed);
        return removed;
    }

    // The waiting names whose file exists now, oldest first: each becomes the representative of its file unless a
    // registered one still reaches the file (a stale one is replaced), and leaves the list.
    private void Resolve()
    {
        foreach (var waiting in _awaiting.Snapshot())
        {
            if (probe.Read(waiting) is not { } id) continue;
            _awaiting.Remove(waiting);
            Represent(id, waiting);
        }
    }

    // The representative of the file: the name itself when none is registered; a registered one that still reaches
    // the file; else the registered one is stale and is replaced against that exact value, so a replacement a racing
    // thread made is never overwritten and the loser of a race takes the winner's.
    private string Represent(FileId id, string name)
    {
        while (true)
        {
            if (_representatives.TryAdd(id, name))
            {
                Added();
                return name;
            }
            if (!_representatives.TryGetValue(id, out var known)) continue;
            if (string.Equals(known, name, StringComparison.Ordinal) || Reaches(known, id)) return known;
            if (_representatives.TryUpdate(id, name, known)) return name;
        }
    }

    private bool Reaches(string name, FileId id) => probe.Read(name) is { } now && now == id;

    // One caller at a time sweeps when the representatives reach the threshold, and sets the next threshold from what
    // stays.
    private void Added()
    {
        if (Interlocked.Increment(ref _size) < Volatile.Read(ref _threshold)) return;
        if (Interlocked.CompareExchange(ref _sweeping, 1, 0) != 0) return;
        try
        {
            Sweep();
            Volatile.Write(ref _threshold, Math.Max(SweepMinimum, 2 * Volatile.Read(ref _size)));
        }
        finally
        {
            Volatile.Write(ref _sweeping, 0);
        }
    }
}
