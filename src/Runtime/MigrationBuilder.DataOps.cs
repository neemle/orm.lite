#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite;

public sealed partial class MigrationBuilder
{
    /// <summary>
    /// Changes, in one statement of this migration's unit, the rows of <paramref name="table"/> for which
    /// <paramref name="where"/> is true: each column of <paramref name="set"/> is set to its term. Every right-hand side reads
    /// the row as it was before the statement (a swap of two columns works), a column is assigned once, and a row for which
    /// the predicate is NULL is left alone. A statement that matches no row is a successful no-op. The filter is required:
    /// there is no overload without it, because a forgotten filter in a migration that cannot be reverted is the one mistake
    /// that cannot be undone; to change every row say so with <see cref="ColumnPredicate.Always"/>. The values are typed
    /// literals written by the provider, never statement text, so a secret must not be a migration value: the statement text,
    /// literals included, shows in diagnostics. The op is lossy and has no derived inverse, so a migration that holds one
    /// writes its own Down or is declared Irreversible. The rows of a table the library keeps for itself (its migration
    /// history, its row history and, on SQLite, its object markers) are not changed by a migration: that is refused by name
    /// before any statement runs. A document value cannot be written, only a member read from one.
    /// </summary>
    /// <param name="table">The table's name: not empty, with no NUL character and no lone surrogate.</param>
    /// <param name="set">The assignments, at least one, none repeating a column.</param>
    /// <param name="where">The rows to change.</param>
    public MigrationBuilder UpdateData(string table, IReadOnlyList<ColumnAssignment> set, ColumnPredicate where)
    {
        var name = TableOf(table, nameof(UpdateData));
        if (set is null) throw new ArgumentNullException(nameof(set), "UpdateData needs the assignments to make.");
        if (set.Count == 0) throw new ArgumentException("UpdateData needs at least one assignment.", nameof(set));
        var assignments = new Assignment[set.Count];
        for (var i = 0; i < set.Count; i++)
        {
            if (set[i] is null) throw new ArgumentNullException(nameof(set) + "[" + i + "]", "UpdateData holds a null assignment.");
            assignments[i] = set[i].ToNode();
            for (var earlier = 0; earlier < i; earlier++)
                if (string.Equals(assignments[earlier].Target.Column, assignments[i].Target.Column, StringComparison.Ordinal))
                    throw new ArgumentException(
                        $"UpdateData assigns the column '{assignments[i].Target.Column}' twice (set[{earlier}] and set[{i}]); a column is assigned once.",
                        nameof(set));
        }
        var filter = FilterOf(where, nameof(UpdateData));
        return Add(new UpdateData(name, NodeList.Of(assignments), filter));
    }

    /// <summary>
    /// Deletes, in one statement of this migration's unit, the rows of <paramref name="table"/> for which
    /// <paramref name="where"/> is true. The semantics are those of <see cref="UpdateData"/>: the filter is required (to
    /// delete every row say so with <see cref="ColumnPredicate.Always"/>), a row for which it is NULL is kept, no match is a
    /// no-op, the rows of a table the library keeps for itself are refused by name, and the op has no derived inverse. Rows
    /// removed by a foreign key action of the delete are part of the statement and are not counted in its row count. The
    /// overload that takes a column and values is unchanged.
    /// </summary>
    /// <param name="table">The table's name: not empty, with no NUL character and no lone surrogate.</param>
    /// <param name="where">The rows to delete.</param>
    public MigrationBuilder DeleteData(string table, ColumnPredicate where)
    {
        var name = TableOf(table, nameof(DeleteData));
        return Add(new DeleteDataWhere(name, FilterOf(where, nameof(DeleteData))));
    }

    // The table of a set-based data op: given, not blank, and a text a quoted name can carry. The refusal names the member.
    private static string TableOf(string? table, string member)
    {
        if (table is null) throw new ArgumentNullException(nameof(table), member + " needs the name of the table.");
        if (string.IsNullOrWhiteSpace(table)) throw new ArgumentException(member + ": the table name is empty or blank.", nameof(table));
        return DdlLiterals.TextDefect(table) is { } defect
            ? throw new ArgumentException(member + ": the table name holds " + defect + "; remove it from the name.", nameof(table))
            : table;
    }

    private static Node FilterOf(ColumnPredicate? where, string member) =>
        (where ?? throw new ArgumentNullException(nameof(where), member + " needs a filter; to touch every row pass ColumnPredicate.Always().")).ToNode();
}
