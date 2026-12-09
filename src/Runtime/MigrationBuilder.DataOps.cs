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
    /// <see cref="DeleteData"/>, which takes a column and values, is unchanged and is the only member of its name.
    /// </summary>
    /// <param name="table">The table's name: not empty, with no NUL character and no lone surrogate.</param>
    /// <param name="where">The rows to delete.</param>
    public MigrationBuilder DeleteDataWhere(string table, ColumnPredicate where)
    {
        var name = TableOf(table, nameof(DeleteDataWhere));
        return Add(new DeleteDataWhere(name, FilterOf(where, nameof(DeleteDataWhere))));
    }

    /// <summary>
    /// Inserts, in one statement of this migration's unit, the rows of a select written by table and column name into
    /// <paramref name="table"/>: the projection of <paramref name="source"/> fills <paramref name="columns"/> by position. No
    /// entity class is involved, so a historical migration can backfill one table from others. A target column that is left out takes
    /// its default or identity value; a named identity column takes the projected value, and a PostgreSQL sequence behind it is not
    /// advanced (as for a raw explicit key). The library writes no cast: a value the engine refuses for the column fails the
    /// unit with the engine's error and the unit is rolled back, and an engine that accepts it by affinity (SQLite, without a STRICT
    /// table or a CHECK) stores it. With <paramref name="conflictKey"/> a source row whose key already exists in the target is skipped
    /// (do nothing; the key must be a unique index or the primary key, otherwise the engine's error), which needs the
    /// <see cref="Capability.Upsert"/> capability; without it a duplicate is the engine's error. The statement's row count is the
    /// rows inserted and is carried by its statement event; the migration itself returns nothing. The op has no derived
    /// inverse (the rows it copied are not recorded), so a migration that holds one writes its own Down or is declared Irreversible.
    /// The rows of a table the library keeps for itself (its migration history, its row history and, on SQLite, its object markers)
    /// are not inserted into by a migration: that is refused by name before any statement runs (such a table may be a source).
    /// Inside the unit a violated constraint is the driver's exception.
    /// </summary>
    /// <param name="table">The target table's name: not empty, with no NUL character and no lone surrogate.</param>
    /// <param name="columns">The target columns, at least one, none repeating.</param>
    /// <param name="source">The select whose rows are inserted; its projection has exactly as many terms as there are columns.</param>
    /// <param name="conflictKey">Null for a plain insert; otherwise the columns of the unique key on which a row that exists is skipped.</param>
    public MigrationBuilder InsertSelect(string table, IReadOnlyList<string> columns, SelectSource source, IReadOnlyList<string>? conflictKey = null)
    {
        var name = TableOf(table, nameof(InsertSelect));
        var targets = ColumnNames(columns, nameof(columns), nameof(InsertSelect));
        if (source is null) throw new ArgumentNullException(nameof(source), "InsertSelect needs the select source.");
        if (source.ProjectionCount == 0)
            throw new ArgumentException("InsertSelect: the source has no projection; call Select on it with the terms to insert.", nameof(source));
        if (source.ProjectionCount != targets.Count)
            throw new ArgumentException(
                $"InsertSelect: the source projects {source.ProjectionCount} term(s) but {targets.Count} target column(s) are named; they correspond by position.",
                nameof(source));
        Conflict? conflict = null;
        if (conflictKey is not null)
        {
            if (conflictKey.Count == 0) throw new ArgumentException("InsertSelect: the conflict key names no column; pass null for a plain insert.", nameof(conflictKey));
            conflict = new Conflict(DdlLiterals.Columns(ColumnNames(conflictKey, nameof(conflictKey), nameof(InsertSelect))));
        }
        return Add(new InsertSelect(name, DdlLiterals.Columns(targets), source.ToNode(), conflict));
    }

    // A list of column names: given, not empty, each name valid and none repeating (the refusal names the column and both positions).
    private static List<string> ColumnNames(IReadOnlyList<string>? columns, string argument, string member)
    {
        if (columns is null) throw new ArgumentNullException(argument, member + " needs the column names.");
        if (columns.Count == 0) throw new ArgumentException(member + " needs at least one column.", argument);
        var names = new List<string>(columns.Count);
        for (var i = 0; i < columns.Count; i++)
        {
            var column = ColumnValue.Name(columns[i], argument + "[" + i + "]");
            for (var earlier = 0; earlier < i; earlier++)
                if (string.Equals(names[earlier], column, StringComparison.Ordinal))
                    throw new ArgumentException($"{member} names the column '{column}' twice ({argument}[{earlier}] and {argument}[{i}]).", argument);
            names.Add(column);
        }
        return names;
    }

    // The table of a set-based data op: given, not blank, and a text a quoted name can carry. The refusal names the member.
    private static string TableOf(string? table, string member)
    {
        if (table is null) throw new ArgumentNullException(nameof(table), member + " needs the name of the table.");
        if (string.IsNullOrWhiteSpace(table)) throw new ArgumentException(member + ": the table name is empty or blank.", nameof(table));
        return TextDefects.Of(table) is { } defect
            ? throw new ArgumentException(member + ": the table name holds " + defect + "; remove it from the name.", nameof(table))
            : table;
    }

    private static Node FilterOf(ColumnPredicate? where, string member) =>
        (where ?? throw new ArgumentNullException(nameof(where), member + " needs a filter; to touch every row pass ColumnPredicate.Always().")).ToNode();
}
