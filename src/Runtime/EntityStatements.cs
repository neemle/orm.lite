#nullable enable
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite;

public static class EntityStatements
{
    private const string InsertPrefix = "p";

    private const string SetPrefix = "s";

    private const string KeyAlias = "k";

    private const string UpdateKeyAlias = "key";

    private const string ThisAlias = "a";

    private const string OtherAlias = "b";

    private const string OtherTableAlias = "o";

    private const string VersionAlias = "v";

    private const string JoinTableAlias = "j";

    public static Node Insert(EntityDescriptor d, IReadOnlyList<object?> values)
    {
        RequireTable(d);
        RequireWidth(d, values);
        if (d.KeyGenerated) return GeneratedInsert(d, values);
        var cells = d.Columns.Select((c, i) => Cell(c, new Param(i, InsertValue(d, c, values[i]), InsertPrefix + i))).ToList();
        return InsertOf(d, cells);
    }

    // ORML-120: the database produces the key, so the key column is left out and the row's new key is returned.
    private static Insert GeneratedInsert(EntityDescriptor d, IReadOnlyList<object?> values)
    {
        var key = d.SoleKey!;
        var columns = new List<string>();
        var cells = new List<Node>();
        for (var i = 0; i < d.Columns.Count; i++)
        {
            var c = d.Columns[i];
            if (ReferenceEquals(c, key)) continue;
            columns.Add(c.Column);
            cells.Add(Cell(c, new Param(cells.Count, InsertValue(d, c, values[i]), InsertPrefix + cells.Count)));
        }
        return new Insert(Table(d), ColumnList(columns), [new ValuesRow(NodeList.Of(cells))],
            Returning: new Returning([new ColumnRef(key.Column)]));
    }

    // ORML-121: a new row starts at version 1, whatever the entity carried.
    private static object? InsertValue(EntityDescriptor d, ColumnDescriptor c, object? value) =>
        ReferenceEquals(c, d.Version) ? 1L : value;

    public static InvalidOperationException ReadOnlyView(string table) =>
        new(table + " is a view; a view is read-only, so no insert, update or delete can be built on it.");

    private static void RequireTable(EntityDescriptor d)
    {
        if (d.IsView) throw ReadOnlyView(d.Table);
    }

    private static Insert InsertOf(EntityDescriptor d, List<Node> cells) =>
        new(Table(d), ColumnList(d.Columns.Select(c => c.Column)), [new ValuesRow(NodeList.Of(cells))]);

    public static Node Get(EntityDescriptor d, object? key)
    {
        var column = RequireKey(d);
        var terms = KeyTerms(d, column, new Param(0, key, KeyAlias));
        return new Select(NodeList.Of(EntityProjection.Selected(d)), Table(d),
            new Where(NodeList.Of(terms)));
    }

    /// <summary>ORML-119: the get by the complete key, every key part bound and joined with AND, in key order.</summary>
    public static Node GetByKey(EntityDescriptor d, IReadOnlyList<object?> key)
    {
        var terms = KeyTerms(d, RequireKeys(d, key), key, 0, KeyAlias);
        return new Select(NodeList.Of(EntityProjection.Selected(d)), Table(d),
            new Where(NodeList.Of(terms)));
    }

    public static Node Update(EntityDescriptor d, IReadOnlyList<object?> values)
    {
        RequireTable(d);
        RequireWidth(d, values);
        var keys = RequireKeys(d);
        var set = d.SetColumns;
        if (set.Count == 0)
            throw new InvalidOperationException(d.ClrType + " has no column outside its key to update.");
        var assignments = new List<Node>(set.Count + 1);
        for (var i = 0; i < set.Count; i++)
            assignments.Add(new Assignment(new ColumnRef(set[i].Column), Cell(set[i], new Param(i, ValueOf(d, values, set[i]), SetPrefix + i))));
        if (d.Version is { } version)
            assignments.Add(new Assignment(new ColumnRef(version.Column), new Plus(new ColumnRef(version.Column), new IntLit(1))));
        var key = keys.Select(k => ValueOf(d, values, k)).ToList();
        var kind = d.DiscriminatorDescriptor is { } discriminator ? ValueOf(d, values, discriminator) : null;
        var terms = KeyTerms(d, keys, key, set.Count, UpdateKeyAlias, kind).ToList();
        if (d.Version is { } expected)
            terms.Add(new Compare(CompareOp.Equal, new ColumnRef(expected.Column),
                new Param(set.Count + keys.Count + KindCount(d, kind), Advancing(d, ValueOf(d, values, expected)), VersionAlias)));
        return new Update(Table(d), NodeList.Of(assignments), new Where(NodeList.Of(terms)));
    }

    public static Node Delete(EntityDescriptor d, object? key)
    {
        RequireTable(d);
        var column = RequireKey(d);
        var where = new Where(NodeList.Of(KeyTerms(d, column, new Param(0, key, KeyAlias))));
        return d.Soft is null
            ? new Delete(Table(d), where)
            : new Update(Table(d), [new Assignment(new ColumnRef(d.Soft.Column), new ClockNow())], where);
    }

    /// <summary>
    /// ORML-119/121: the delete by the complete key. A versioned entity also matches the version it carries, and its soft
    /// delete advances the version like any other change.
    /// </summary>
    public static Node DeleteByKey(EntityDescriptor d, IReadOnlyList<object?> key, object? version = null)
    {
        RequireTable(d);
        var terms = KeyTerms(d, RequireKeys(d, key), key, 0, KeyAlias).ToList();
        if (d.Version is { } expected)
            terms.Add(new Compare(CompareOp.Equal, new ColumnRef(expected.Column),
                new Param(key.Count + KindCount(d, null), d.Soft is null ? version : Advancing(d, version), VersionAlias)));
        var where = new Where(NodeList.Of(terms));
        if (d.Soft is null) return new Delete(Table(d), where);
        var assignments = new List<Node> { new Assignment(new ColumnRef(d.Soft.Column), new ClockNow()) };
        if (d.Version is { } advanced)
            assignments.Add(new Assignment(new ColumnRef(advanced.Column), new Plus(new ColumnRef(advanced.Column), new IntLit(1))));
        return new Update(Table(d), NodeList.Of(assignments), where);
    }

    private static TableRef Table(EntityDescriptor d) =>
        new(d.Table) { Facts = new TableFacts(d.Soft?.Column, VersionedWrite.Versioned(d.Soft)) };

    public static Node LoadLinked(EntityDescriptor d, ManyToManyDescriptor link, object? thisKey) =>
        LoadLinked(d, link, thisKey, null);

    public static Node LoadLinked(EntityDescriptor d, ManyToManyDescriptor link, object? thisKey,
        EntityDescriptor? target)
    {
        var terms = new List<Node> { new Compare(CompareOp.Equal, Of(JoinTableAlias, link.ThisKey), new Param(0, thisKey, KeyAlias)) };
        var join = new InnerJoin(
            new TableRef(link.JoinTable, JoinTableAlias),
            new Compare(CompareOp.Equal, Of(JoinTableAlias, link.OtherKey), Of(OtherTableAlias, link.OtherKeyColumn)));
        return new Select(
            NodeList.Of(EntityProjection.Selected(target, OtherTableAlias)),
            new TableRef(link.OtherTable, OtherTableAlias) { Facts = new TableFacts(link.OtherSoftColumn, VersionedWrite.Versioned(target?.Soft) || OrmMeta.ScopeOf(link.OtherTable)?.Versioned == true) },
            new Where(NodeList.Of(terms)),
            Joins: [join]);
    }

    public static Node AddLink(ManyToManyDescriptor link, object? thisId, object? otherId) =>
        new Insert(
            new TableRef(link.JoinTable),
            ColumnList([link.ThisKey, link.OtherKey]),
            [new ValuesRow([new Param(0, thisId, ThisAlias), new Param(1, otherId, OtherAlias)])],
            new Conflict(NodeList.Empty));

    public static Node RemoveLink(ManyToManyDescriptor link, object? thisId, object? otherId) =>
        new Delete(
            new TableRef(link.JoinTable),
            new Where([
                new Compare(CompareOp.Equal, new ColumnRef(link.ThisKey), new Param(0, thisId, ThisAlias)),
                new Compare(CompareOp.Equal, new ColumnRef(link.OtherKey), new Param(1, otherId, OtherAlias)),
            ]));

    public static IReadOnlyList<Node> CreateTables(EntityDescriptor d)
    {
        var created = new List<Node>();
        if (!d.Managed) return created;
        if (VersionedWrite.Versioned(d.Soft)) return VersionedTable(d);
        if (d.IsCompositeKey)
        {
            // ORML-119: one ordered PRIMARY KEY over every part; each part is NOT NULL and none is a key on its own.
            var parts = d.Columns.Select(c => c.Key ? new ColumnDef(c.Column, new TypeRef(c.Type, c.Precision, c.Scale), false) : (Node)Definition(c))
                .Append(new TablePrimaryKey(ColumnList(d.KeyColumns.Select(k => k.Column))));
            created.Add(new CreateTable(d.Table, NodeList.Of(parts)));
            return created;
        }
        created.Add(new CreateTable(d.Table, NodeList.Of(d.Columns.Select(c =>
            Definition(c) with { Generated = d.KeyGenerated && c.Key }))));
        return created;
    }

    private static IReadOnlyList<Node> VersionedTable(EntityDescriptor d)
    {
        if (d.KeyGenerated)
            throw new RowHistoryModeException(d.Table, RowHistoryMode.Orm, RowHistoryRefusal.NotAvailable,
                "a database-generated key (the key is part of the primary key (key, _ver))");
        var keys = d.KeyColumns.Select(k => k.Column).ToList();
        var parts = d.Columns.Select(c => c.Key ? new ColumnDef(c.Column, new TypeRef(c.Type, c.Precision, c.Scale), false) : (Node)Definition(c)).ToList();
        parts.Add(new ColumnDef(VersionedWrite.Ver, new TypeRef(ColumnType.Int64), false, false, Defaults.Number(1)));
        parts.Add(new ColumnDef(VersionedWrite.Cur, new TypeRef(ColumnType.Int32), true, false, Defaults.Number(1)));
        parts.Add(new ColumnDef(VersionedWrite.At, new TypeRef(ColumnType.Timestamp), false, false, Defaults.Now));
        parts.Add(new ColumnDef(VersionedWrite.Actor, new TypeRef(ColumnType.Text), true));
        parts.Add(new ColumnDef(VersionedWrite.Tx, new TypeRef(ColumnType.Int64), true));
        parts.Add(new TablePrimaryKey(ColumnList(keys.Append(VersionedWrite.Ver))));
        return [
            new CreateTable(d.Table, NodeList.Of(parts)),
            new CreateIndex(d.Table + "_cur_key", d.Table, ColumnList(keys.Append(VersionedWrite.Cur)), true),
        ];
    }

    public static IReadOnlyList<Node> CreateJoinTables(EntityDescriptor d)
    {
        var created = new List<Node>();
        if (!d.Managed) return created;
        foreach (var link in d.ManyToMany.Where(l => l.Pure))
            created.Add(new CreateTable(link.JoinTable, [
                new ColumnDef(link.ThisKey, new TypeRef(ColumnType.Uuid), false),
                new ColumnDef(link.OtherKey, new TypeRef(ColumnType.Uuid), false),
                new TablePrimaryKey(ColumnList([link.ThisKey, link.OtherKey])),
            ]));
        return created;
    }

    public static IReadOnlyList<CreateIndex> CreateIndexes(EntityDescriptor d) =>
        d.Managed ? d.Indexes.Select(i => CreateIndex(d, i)).ToList() : [];

    public static IReadOnlyList<ReconcileIndex> ReconcileIndexes(EntityDescriptor d)
    {
        var items = new List<ReconcileIndex>();
        if (!d.Managed) return items;
        foreach (var index in d.Indexes)
        {
            var live = IsLive(d, index);
            var guard = index.Columns.Concat(index.Filter.Select(f => f.Column)).Concat(live ? [d.Soft!.Column] : []).Distinct(StringComparer.Ordinal);
            items.Add(new ReconcileIndex(CreateIndex(d, index), ColumnList(guard), live && index.IsKey ? ColumnList(index.Columns) : null));
        }
        return items;
    }

    private static bool IsLive(EntityDescriptor d, IndexDescriptor index) => index.LiveOnly && d.Soft is not null;

    private const string DecimalTermMessage =
        "Index '{0}' on '{1}': column '{2}' is a decimal, which is ordered and compared as a number, so a collation or a lowered term on it is refused; index the column as it is.";

    private static CreateIndex CreateIndex(EntityDescriptor d, IndexDescriptor index)
    {
        foreach (var term in index.Terms.Where(t => !t.IsKey))
            if (d.Columns.Any(c => c.Type == ColumnType.Decimal && c.Column == term.Column))
                throw new NotSupportedException(string.Format(System.Globalization.CultureInfo.InvariantCulture, DecimalTermMessage, index.Name, d.Table, term.Column));
        var predicate = new List<Node>();
        if (IsLive(d, index)) predicate.Add(new IsNull(new ColumnRef(d.Soft!.Column)));
        predicate.AddRange(index.Filter.Select(f => f.ToNode()));
        var terms = index.Terms.Select(t => t.ToNode());
        if (index.Unique && VersionedWrite.Versioned(d.Soft)) terms = terms.Append(new ColumnRef(VersionedWrite.Cur));
        return new(index.Name, d.Table, NodeList.Of(terms), index.Unique, predicate.Count == 0 ? null : new Where(NodeList.Of(predicate)));
    }

    private static ColumnDef Definition(ColumnDescriptor c) =>
        new(c.Column, new TypeRef(c.Type, c.Precision, c.Scale), c.Nullable, c.Key, c.Key || c.Nullable ? null : DefaultOf(c.Type));

    private static Node? DefaultOf(ColumnType type) => type switch
    {
        ColumnType.Text => Defaults.Text(""),
        ColumnType.Bool => Defaults.Flag(false),
        ColumnType.Int32 or ColumnType.Int64 or ColumnType.Double => Defaults.Number(0),
        ColumnType.Timestamp => Defaults.Now,
        ColumnType.Json => Defaults.EmptyDocument,
        _ => null,
    };

    private static Node Cell(ColumnDescriptor c, Param parameter) =>
        c.Type == ColumnType.Json ? new Cast(parameter, CastType.Json) : parameter;

    private static ColumnRef Of(string alias, string column) => new(column, new AliasRef(alias));

    private static NodeList ColumnList(IEnumerable<string> columns) => NodeList.Of(columns.Select(c => (Node)new ColumnRef(c)));

    private static IEnumerable<Node> KeyTerms(EntityDescriptor d, ColumnDescriptor key, Param value, object? kind = null)
    {
        yield return new Compare(CompareOp.Equal, new ColumnRef(key.Column), value);
        if ((kind ?? d.DiscriminatorValue) is { } family)
            yield return new Compare(CompareOp.Equal, new ColumnRef(d.DiscriminatorColumn!), new Param(value.Ordinal + 1, family, "kind"));
    }

    // One equality per key part, each part its own parameter; a single key keeps the plain alias it always had. A family
    // member's keyed statement also matches its discriminator, bound right after the key parts (ORML-123).
    private static IEnumerable<Node> KeyTerms(
        EntityDescriptor d, IReadOnlyList<ColumnDescriptor> keys, IReadOnlyList<object?> values, int first, string alias,
        object? kind = null)
    {
        for (var i = 0; i < keys.Count; i++)
            yield return new Compare(CompareOp.Equal, new ColumnRef(keys[i].Column),
                new Param(first + i, values[i], keys.Count == 1 ? alias : alias + i));
        if ((kind ?? d.DiscriminatorValue) is { } family)
            yield return new Compare(CompareOp.Equal, new ColumnRef(d.DiscriminatorColumn!), new Param(first + keys.Count, family, "kind"));
    }

    // The number of parameters the discriminator term adds after the key parts: one for a family member, else none.
    private static int KindCount(EntityDescriptor d, object? kind) => (kind ?? d.DiscriminatorValue) is null ? 0 : 1;

    // A declared composite key is taken whole; anything else is the sole key, refused as before when there is none.
    private static IReadOnlyList<ColumnDescriptor> RequireKeys(EntityDescriptor d)
    {
        var keys = d.KeyColumns;
        return d.IsCompositeKey ? keys : [RequireKey(d)];
    }

    // ORML-121: a statement that advances the version refuses the largest one before any SQL, rather than let it wrap.
    private static object? Advancing(EntityDescriptor d, object? version) =>
        Convert.ToInt64(version, CultureInfo.InvariantCulture) == long.MaxValue
            ? throw new InvalidOperationException(d.ClrType + ": the row version is at its largest value and cannot "
                + "advance, so nothing was written.")
            : version;

    private static IReadOnlyList<ColumnDescriptor> RequireKeys(EntityDescriptor d, IReadOnlyList<object?> key)
    {
        ArgumentNullException.ThrowIfNull(key);
        var keys = RequireKeys(d);
        if (key.Count != keys.Count)
            throw new ArgumentException(d.ClrType + " has a key of " + keys.Count + " part(s) and " + key.Count
                + " value(s) were given; a keyed statement takes the complete key.", nameof(key));
        return keys;
    }

    private static ColumnDescriptor RequireKey(EntityDescriptor d) =>
        d.SoleKey ?? throw (d.Key is null ? NoKey(d) : CompositeKey(d));

    private static InvalidOperationException NoKey(EntityDescriptor d) =>
        new(d.ClrType + " has no [Key] property; a statement by key needs one.");

    // ORML-61: a statement by key filters on ONE key column, so a descriptor with several [Key] flags is refused
    // instead of silently matching on the first (an UPDATE or DELETE would then touch every row sharing it).
    private static InvalidOperationException CompositeKey(EntityDescriptor d) =>
        new(d.ClrType + " has more than one [Key] property; a statement by key filters on a single key column, "
            + "so it is refused rather than matching on the first.");

    private static object? ValueOf(EntityDescriptor d, IReadOnlyList<object?> values, ColumnDescriptor column)
    {
        for (var i = 0; i < d.Columns.Count; i++)
            if (ReferenceEquals(d.Columns[i], column)) return values[i];
        throw new ArgumentException("not a column of " + d.ClrType, nameof(column));
    }

    private static void RequireWidth(EntityDescriptor d, IReadOnlyList<object?> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        if (values.Count != d.Columns.Count)
            throw new ArgumentException(d.ClrType + " has " + d.Columns.Count + " columns and the row carries " + values.Count + ".", nameof(values));
    }
}
