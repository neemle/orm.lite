#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite;

/// <summary>
/// The rows an <see cref="MigrationBuilder.InsertSelect"/> copies, written by table and column name so a historical migration
/// never depends on an entity class: one table with an alias, any number of inner and left joins on a
/// <see cref="ColumnPredicate"/>, a projection of <see cref="ColumnValue"/> terms, an optional filter and an optional DISTINCT.
/// A source is immutable, every method returns a new one, no member takes SQL text or a node, and each table is given a plain
/// alias that is not a reserved word (the one name the statement writes unquoted), so a column of a table is named
/// <see cref="ColumnValue.Column(string, string)"/> by that alias. An alias that no source declares is the engine's error.
/// </summary>
public sealed class SelectSource
{
    private readonly TableRef _from;
    private readonly IReadOnlyList<Node> _joins;
    private readonly IReadOnlyList<ColumnValue>? _terms;
    private readonly ColumnPredicate? _where;
    private readonly bool _distinct;

    private SelectSource(TableRef from, IReadOnlyList<Node> joins, IReadOnlyList<ColumnValue>? terms, ColumnPredicate? where, bool distinct)
    {
        _from = from;
        _joins = joins;
        _terms = terms;
        _where = where;
        _distinct = distinct;
    }

    /// <summary>Starts a source from one table.</summary>
    /// <param name="table">The table's name: not empty, with no NUL character and no lone surrogate.</param>
    /// <param name="alias">The alias the table is known by in this source: required, plain and not a reserved word.</param>
    public static SelectSource From(string table, string alias) => new(TableOf(table, alias), [], null, null, false);

    /// <summary>Adds an inner join: a source row with no match in <paramref name="table"/> is left out.</summary>
    /// <param name="table">The joined table's name.</param>
    /// <param name="alias">Its alias: required, plain, not a reserved word, and not equal (ignoring ASCII case) to another alias of this source; a self-join uses two.</param>
    /// <param name="on">The join condition, over the columns of the sources by alias; <see cref="ColumnPredicate.Always"/> is a cross join.</param>
    public SelectSource InnerJoin(string table, string alias, ColumnPredicate on) =>
        Join(table, alias, on, joined => new InnerJoin(joined, OnOf(on)));

    /// <summary>Adds a left join: a source row with no match is kept and the columns of <paramref name="table"/> are NULL.</summary>
    /// <param name="table">The joined table's name.</param>
    /// <param name="alias">Its alias: as for <see cref="InnerJoin"/>.</param>
    /// <param name="on">The join condition; a condition on the joined side belongs here and not in the filter, which would turn the join into an inner one.</param>
    public SelectSource LeftJoin(string table, string alias, ColumnPredicate on) =>
        Join(table, alias, on, joined => new LeftJoin(joined, OnOf(on)));

    /// <summary>The projection: the terms whose values are inserted, by position, into the target columns. Given exactly once.</summary>
    /// <param name="terms">At least one term, none null.</param>
    public SelectSource Select(params ColumnValue[] terms)
    {
        if (_terms is not null) throw new InvalidOperationException("SelectSource.Select was already called; a source has one projection.");
        if (terms is null) throw new ArgumentNullException(nameof(terms), "Select needs the terms to project.");
        if (terms.Length == 0) throw new ArgumentException("Select needs at least one term.", nameof(terms));
        for (var i = 0; i < terms.Length; i++) ColumnValue.Operand(terms[i], nameof(terms) + "[" + i + "]");
        return new SelectSource(_from, _joins, [.. terms], _where, _distinct);
    }

    /// <summary>The filter: only the source rows for which it is true are copied (a row for which it is NULL is not). At most once; omitted, every row is.</summary>
    /// <param name="where">The filter, over the columns of the sources by alias.</param>
    public SelectSource Where(ColumnPredicate where)
    {
        if (_where is not null) throw new InvalidOperationException("SelectSource.Where was already called; a replaced filter would change the source silently.");
        if (where is null) throw new ArgumentNullException(nameof(where), "Where needs a filter.");
        return new SelectSource(_from, _joins, _terms, where, _distinct);
    }

    /// <summary>Copies each distinct projected row once. At most once. On PostgreSQL a literal term (text, uuid, timestamp, NULL) that is not a column of a typed source is read as text under DISTINCT, so the engine refuses it for a column that is not text.</summary>
    public SelectSource Distinct()
    {
        if (_distinct) throw new InvalidOperationException("SelectSource.Distinct was already called.");
        return new SelectSource(_from, _joins, _terms, _where, true);
    }

    // The number of projected terms, or zero when Select was not called.
    internal int ProjectionCount => _terms?.Count ?? 0;

    // The select the source stands for. A source with no projection is refused by the builder before this is called.
    internal Select ToNode() => new(
        NodeList.Of(_terms!.Select(t => t.ToNode())),
        _from,
        _where is null ? null : new Where(NodeList.Of([_where.ToNode()])),
        Joins: _joins.Count == 0 ? null : NodeList.Of(_joins))
    { Distinct = _distinct };

    // An alias of a source or of a qualified column: given, plain and not a reserved word.
    internal static string AliasOf(string? alias, string argument)
    {
        if (alias is null) throw new ArgumentNullException(argument, "an alias is required: a table of a select source is always aliased.");
        return StatementShape.BareName(alias, "the alias '" + alias + "'") is { } defect
            ? throw new ArgumentException(defect + "; an alias is a plain name (letters, digits and underscore, not starting with a digit) that is not a reserved word.", argument)
            : alias;
    }

    private static TableRef TableOf(string? table, string? alias)
    {
        if (table is null) throw new ArgumentNullException(nameof(table), "a table name is required.");
        if (string.IsNullOrWhiteSpace(table)) throw new ArgumentException("the table name is empty or blank.", nameof(table));
        if (DdlLiterals.TextDefect(table) is { } defect)
            throw new ArgumentException("the table name holds " + defect + "; remove it from the name.", nameof(table));
        return new TableRef(table, AliasOf(alias, nameof(alias)));
    }

    private static Node OnOf(ColumnPredicate? on) =>
        (on ?? throw new ArgumentNullException(nameof(on), "a join needs its condition; ColumnPredicate.Always() is a cross join.")).ToNode();

    // The aliases this source has declared, the first table's and each join's.
    private IEnumerable<string?> Aliases() =>
        _joins.Select(j => j is InnerJoin inner ? inner.Table.Alias : ((LeftJoin)j).Table.Alias).Prepend(_from.Alias);

    private SelectSource Join(string table, string alias, ColumnPredicate on, Func<TableRef, Node> make)
    {
        var joined = TableOf(table, alias);
        _ = OnOf(on);
        if (Aliases().Any(a => string.Equals(a, joined.Alias, StringComparison.OrdinalIgnoreCase)))
            throw new ArgumentException("the alias '" + joined.Alias + "' is already used in this source (aliases are compared ignoring ASCII case); a self-join uses two aliases.", nameof(alias));
        return new SelectSource(_from, [.. _joins, make(joined)], _terms, _where, _distinct);
    }
}
