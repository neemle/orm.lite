using System.Collections;
using System.Data;
using System.Data.Common;

namespace Neemle.OrmLite.Tests.Unit.Maintenance;

// Every effect a maintenance call has on the doubles, in order.
internal sealed class Journal
{
    private readonly List<string> _entries = [];

    internal IReadOnlyList<string> Entries => _entries;

    internal void Add(string entry) => _entries.Add(entry);

    internal int Count(string entry) => _entries.Count(e => e == entry);
}
