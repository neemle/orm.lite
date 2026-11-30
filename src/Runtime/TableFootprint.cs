#nullable enable
using System;
using System.Collections.Generic;

namespace Neemle.OrmLite;

// The tables one statement reads and the common table expressions it names, both compared ignoring case (SQLite
// matches names that way even when quoted). A name equal to a table the statement reads would make that read return
// the named rows instead, wherever the read stands (the reader, a WhereIn subquery, a correlated filter, another
// definition), and two different definitions of one name would leave the database to pick one; both are refused as
// the query is composed, before any statement runs. A query over a named read does not read a table of that name, so
// db.Query(cte) is not a read of its own name.
internal sealed class TableFootprint
{
    private readonly Dictionary<string, string> _reads = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, (string Name, object Source)> _names = new(StringComparer.OrdinalIgnoreCase);

    internal bool Mentions(string name) => _reads.ContainsKey(name) || _names.ContainsKey(name);

    // The statement defines a name somewhere, its own WITH or a subquery's.
    internal bool Names => _names.Count != 0;

    internal void Read(string table)
    {
        Check(table);
        _reads.TryAdd(table, table);
    }

    // Refuses a read of the table that a name hides, recording nothing: a view definition reads the query without
    // changing it (ViewColumns.Build).
    internal void Check(string table)
    {
        if (_names.TryGetValue(table, out var named)) throw Hides(named.Name, table);
    }

    internal void Name(string name, object source)
    {
        if (_names.TryGetValue(name, out var named))
        {
            if (ReferenceEquals(named.Source, source)) return;
            throw new InvalidOperationException(
                $"two different common table expressions are named {named.Name} and {name} in one statement; give each "
                + "its own name (names are compared ignoring case).");
        }
        if (_reads.TryGetValue(name, out var table)) throw Hides(name, table);
        _names.Add(name, (name, source));
    }

    // Takes in what a subquery reads and names; refused, it leaves this footprint as it was.
    internal void Merge(TableFootprint other) => Admit(other, null, null);

    // Takes in what a definition reads and names, then its own name; refused, it leaves this footprint as it was.
    internal void Admit(TableFootprint other, string? name, object? source)
    {
        var probe = Copy();
        probe.Add(other, name, source);
        Add(other, name, source);
    }

    internal TableFootprint Copy()
    {
        var copy = new TableFootprint();
        copy.Add(this, null, null);
        return copy;
    }

    // Puts back what a copy held: a translation that failed reads nothing (RenderState.Scoped).
    internal void Restore(TableFootprint copy)
    {
        _reads.Clear();
        _names.Clear();
        Add(copy, null, null);
    }

    private void Add(TableFootprint other, string? name, object? source)
    {
        foreach (var table in other._reads.Values) Read(table);
        foreach (var (named, from) in other._names.Values) Name(named, from);
        if (name is not null) Name(name, source!);
    }

    private static InvalidOperationException Hides(string name, string table) =>
        new($"the common table expression {name} has the name of the table {table} that the statement also reads, so "
            + "it would hide that table; give it another name. Nothing was executed.");
}
