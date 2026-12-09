#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite;

public sealed record ColumnDescriptor(string Property, string Column, ColumnType Type, bool Nullable, bool Key, int Precision = 0, int Scale = 0);

public sealed record IndexDescriptor(string Name, bool Unique, bool LiveOnly, IReadOnlyList<IndexTerm> Terms, IReadOnlyList<IndexCondition> Filter)
{
    public IReadOnlyList<string> Columns => [.. Terms.Select(t => t.Column)];

    public bool IsKey => Filter.Count == 0 && Terms.All(t => t.IsKey);

    public string Shape => Filter.Count == 0 && Terms.All(t => t == new IndexTerm(t.Column))
        ? ""
        : "|" + string.Join(",", Terms.Select(t => t.Identity)) + "|" + string.Join(" and ", Filter.Select(f => f.Identity));
}

public sealed record ManyToManyDescriptor(
    string Navigation,
    string JoinTable,
    string ThisKey,
    string OtherKey,
    string OtherTable,
    string OtherKeyColumn,
    string? OtherSoftColumn,
    bool Pure);

public sealed record SoftDeletion(
    string Property,
    string Column,
    bool Platform,
    string? TenantColumn,
    string? LabelColumn,
    IReadOnlyList<string> Unversioned,
    IReadOnlyList<string> Owners,
    IReadOnlyList<string> Pinned,
    IReadOnlyList<string> StatusColumns,
    string Token)
{
    public RowHistoryMode Mode { get; init; } = RowHistoryMode.Trigger;
}

public sealed class EntityDescriptor
{
    public const int DecimalPrecision = 12;

    public const int DecimalScale = 4;

    private readonly List<ColumnDescriptor> _columns = [];

    private readonly List<IndexDescriptor> _indexes = [];

    private readonly List<CalculatedDescriptor> _calculated = [];

    private readonly List<ManyToManyDescriptor> _manyToMany = [];

    private readonly List<ForeignKeyDescriptor> _foreignKeys = [];

    private readonly List<OneToOneDescriptor> _oneToOnes = [];

    private readonly List<LinkIntent> _linkForeignKeys = [];

    private readonly Dictionary<string, Func<object, string>> _documents = new(StringComparer.Ordinal);

    internal sealed record LinkIntent(string Navigation, LinkForeignKeyEnd End, LinkForeignKeyDeclaration Declaration);

    private EntityDescriptor(string clrType, string table, bool managed)
    {
        ClrType = clrType;
        Table = table;
        Managed = managed;
    }

    public string ClrType { get; }

    public string Table { get; }

    public bool Managed { get; }

    public bool IsView { get; private set; }

    public bool IsMaterializedView { get; private set; }

    public IReadOnlyList<ColumnDescriptor> Columns => _columns;

    public IReadOnlyList<IndexDescriptor> Indexes => _indexes;

    public IReadOnlyList<CalculatedDescriptor> Calculated => _calculated;

    public IReadOnlyList<ManyToManyDescriptor> ManyToMany => _manyToMany;

    public SoftDeletion? Soft { get; private set; }

    /// <summary>The discriminator column of a single-table family, or null for an ordinary entity.</summary>
    public string? DiscriminatorColumn { get; private set; }

    /// <summary>The discriminator value of a family variant; null for the family root and for an ordinary entity.</summary>
    public string? DiscriminatorValue { get; private set; }

    internal ColumnDescriptor? DiscriminatorDescriptor { get; private set; }

    /// <summary>
    /// Declares the discriminator column of a single-table family (a non-null text column, appended to the columns) and,
    /// for a variant, its value: every read, update and delete by key of the variant then also filters on it. An update
    /// never sets the discriminator; it filters on the instance's own value, so no write reclassifies a row.
    /// </summary>
    public EntityDescriptor Discriminator(string column, string? value)
    {
        DiscriminatorDescriptor = new ColumnDescriptor("<discriminator>", column, ColumnType.Text, false, false);
        _columns.Add(DiscriminatorDescriptor);
        DiscriminatorColumn = column;
        DiscriminatorValue = value;
        return this;
    }

    public IReadOnlyList<ForeignKeyDescriptor> ForeignKeys => _foreignKeys;

    public IReadOnlyList<OneToOneDescriptor> OneToOnes => _oneToOnes;

    public EntityDescriptor OneToOne(OneToOneDescriptor relation)
    {
        ArgumentNullException.ThrowIfNull(relation);
        _oneToOnes.Add(relation);
        return this;
    }

    internal IReadOnlyList<LinkIntent> LinkForeignKeys => _linkForeignKeys;

    public EntityDescriptor ForeignKey(ForeignKeyDescriptor definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        _foreignKeys.Add(definition);
        return this;
    }

    public EntityDescriptor LinkForeignKey(string navigation, LinkForeignKeyEnd end,
        LinkForeignKeyDeclaration declaration)
    {
        ArgumentNullException.ThrowIfNull(declaration);
        _linkForeignKeys.Add(new LinkIntent(navigation, end, declaration));
        return this;
    }

    public static EntityDescriptor Of(string clrType, string table, bool managed) =>
        new(clrType ?? throw new ArgumentNullException(nameof(clrType)), table ?? throw new ArgumentNullException(nameof(table)), managed);

    public const int MaxDecimalPrecision = 28;

    public EntityDescriptor View()
    {
        IsView = true;
        return this;
    }

    public EntityDescriptor MaterializedView()
    {
        IsMaterializedView = true;
        return View();
    }

    public EntityDescriptor Property(string property, string column, ColumnType type, bool nullable, bool key, int precision = 0, int scale = 0)
    {
        var (declaredPrecision, declaredScale) = type == ColumnType.Decimal ? DecimalShape(property, precision, scale) : (0, 0);
        _columns.Add(new ColumnDescriptor(property, column, type, nullable, key, declaredPrecision, declaredScale));
        _keyColumns = null;
        return this;
    }

    /// <summary>The codec writer of a JSON column, which turns a typed value of a <see cref="JsonColumnAttribute"/> property into its document.</summary>
    public EntityDescriptor JsonColumn(string property, Func<object, string> write)
    {
        ArgumentNullException.ThrowIfNull(write);
        var column = _columns.FirstOrDefault(c => c.Property == property);
        if (column is not { Type: ColumnType.Json })
            throw new ArgumentException("A JSON column codec needs a JSON property described before it.", nameof(property));
        _documents[column.Column] = write;
        return this;
    }

    /// <summary>
    /// The value a JSON column is written as: a Jsonb as it is, a typed value as the document its codec writes. A null
    /// is SQL NULL, except for the custom fields column (ORML-310, ADR D7), which is NOT NULL and writes a null bag as
    /// the empty object.
    /// </summary>
    internal object? Document(string column, object? value)
    {
        if (value is Jsonb || !_documents.TryGetValue(column, out var write)) return value;
        if (value is not null) return Jsonb.FromStorage(write(value));
        return ReferenceEquals(write, CustomFields.Writer) ? CustomFields.Document(null) : null;
    }

    /// <summary>
    /// The columns whose codec is the custom fields writer (ORML-310): none for an entity without a bag, one for a described
    /// bag. A descriptor built by hand can name the writer on two columns (the generator refuses a second bag, ORMLITE057),
    /// so the caller decides what more than one means instead of this member picking the first.
    /// </summary>
    internal string[] CustomFieldsColumns() =>
        [.. _documents.Where(d => ReferenceEquals(d.Value, CustomFields.Writer)).Select(d => d.Key)];

    public EntityDescriptor CalculatedLower(string property, string alias, string sourceProperty)
    {
        var source = _columns.FirstOrDefault(c => c.Property == sourceProperty);
        if (source is null || source.Type != ColumnType.Text)
            throw new ArgumentException(
                "A calculated Lower source must be a physical text property.", nameof(sourceProperty));
        if (string.IsNullOrWhiteSpace(alias) || _columns.Any(c =>
                string.Equals(c.Column, alias, StringComparison.OrdinalIgnoreCase)
                || string.Equals(c.Property, property, StringComparison.Ordinal))
            || _calculated.Any(c => string.Equals(c.Alias, alias, StringComparison.OrdinalIgnoreCase)
                || string.Equals(c.Property, property, StringComparison.Ordinal)))
            throw new ArgumentException("A calculated field needs a distinct property and read alias.", nameof(alias));
        _calculated.Add(new CalculatedDescriptor(property, alias, source.Column));
        return this;
    }

    private static (int Precision, int Scale) DecimalShape(string property, int precision, int scale)
    {
        if (precision == 0 && scale == 0) return (DecimalPrecision, DecimalScale);
        if (precision is < 1 or > MaxDecimalPrecision || scale < 0 || scale > precision)
            throw new ArgumentOutOfRangeException(nameof(precision), $"[Numeric({precision}, {scale})] on {property} is not a decimal shape: the precision is 1 to {MaxDecimalPrecision} and the scale is 0 to the precision.");
        return (precision, scale);
    }

    public EntityDescriptor Index(string name, bool unique, bool liveOnly, params string[] columns) =>
        Index(name, unique, liveOnly, columns.Select(c => new IndexTerm(c)).ToArray());

    public EntityDescriptor Index(string name, bool unique, bool liveOnly, params IndexTerm[] terms)
    {
        _indexes.Add(new IndexDescriptor(name, unique, liveOnly, terms, []));
        return this;
    }

    public EntityDescriptor Filter(params IndexCondition[] conditions)
    {
        var last = _indexes.Count - 1;
        _indexes[last] = _indexes[last] with { Filter = conditions };
        return this;
    }

    public EntityDescriptor Link(
        string navigation, string joinTable, string thisKey, string otherKey, string otherTable, string otherKeyColumn, string? otherSoftColumn, bool pure)
    {
        _manyToMany.Add(new ManyToManyDescriptor(navigation, joinTable, thisKey, otherKey, otherTable, otherKeyColumn, otherSoftColumn, pure));
        return this;
    }

    public EntityDescriptor SoftDelete(string property, string column, string token)
    {
        Soft = new SoftDeletion(property, column, true, null, null, [], [], [], [], token);
        return this;
    }

    public EntityDescriptor Tenant(string column) => With(s => s with { Platform = false, TenantColumn = column });

    public EntityDescriptor Label(string column) => With(s => s with { LabelColumn = column });

    public EntityDescriptor Unversioned(params string[] columns) => With(s => s with { Unversioned = columns });

    public EntityDescriptor Owners(params string[] columns) => With(s => s with { Owners = columns });

    public EntityDescriptor Pinned(params string[] columns) => With(s => s with { Pinned = columns });

    public EntityDescriptor StatusColumns(params string[] columns) => With(s => s with { StatusColumns = columns });

    public EntityDescriptor History(RowHistoryMode mode)
    {
        if (!Enum.IsDefined(mode)) throw new ArgumentOutOfRangeException(nameof(mode), mode, "not a row history mode");
        Soft = Declared with { Mode = mode };
        return this;
    }

    private SoftDeletion Declared =>
        Soft ?? throw new InvalidOperationException("declare the soft deletion before describing it.");

    private EntityDescriptor With(Func<SoftDeletion, SoftDeletion> change)
    {
        Soft = change(Declared);
        return this;
    }

    public ColumnDescriptor? Key => _columns.FirstOrDefault(c => c.Key);

    private string[]? _compositeKey;

    private IReadOnlyList<ColumnDescriptor>? _keyColumns;

    /// <summary>
    /// Declares the key flags of this descriptor as ONE composite key, in the order given (the [Key(Order = n)] order).
    /// The generated descriptor names every [Key] property once; the generator refuses any other shape (ORMLITE040).
    /// </summary>
    public EntityDescriptor CompositeKey(params string[] properties)
    {
        ArgumentNullException.ThrowIfNull(properties);
        _compositeKey = properties.ToArray();
        _keyColumns = null;
        return this;
    }

    /// <summary>
    /// The key columns in key order: the declared composite order, else the key flags in column order. Empty when the
    /// entity has no key. Built once per declaration; a composite order that does not name every key property exactly
    /// once throws <see cref="InvalidOperationException"/>, so no keyed statement matches a subset of the key.
    /// </summary>
    public IReadOnlyList<ColumnDescriptor> KeyColumns => _keyColumns ??= _compositeKey is { } order
        ? CompositeColumns(order)
        : _columns.Where(c => c.Key).ToArray();

    // ORML-253 (fresh §803 pass 3 P3-F1): every declared name resolves to a column, no name repeats, and the names are
    // exactly the key-flagged properties; anything else would let an update or delete match on part of the key.
    // ORML-264 (P3R2-F1): an empty declaration is refused too, so no keyed statement matches on its row version alone.
    private ColumnDescriptor[] CompositeColumns(string[] order)
    {
        var keys = _columns.Where(c => c.Key).Select(c => c.Property).ToArray();
        var columns = order.Select(p => _columns.FirstOrDefault(c => c.Property == p)).ToArray();
        if (order.Length == 0 || columns.Any(c => c is null) || order.Distinct(StringComparer.Ordinal).Count() != order.Length
            || !keys.ToHashSet(StringComparer.Ordinal).SetEquals(order))
            throw new InvalidOperationException(ClrType + " declares the composite key (" + string.Join(", ", order)
                + ") over the key properties (" + string.Join(", ", keys) + "); a composite key names every key "
                + "property exactly once.");
        return columns!;
    }

    /// <summary>True when the key flags were declared as one ordered composite key.</summary>
    public bool IsCompositeKey => _compositeKey is not null;

    /// <summary>
    /// True when the database produces the value of the sole key on insert. The generator declares it only on a sole
    /// int or long key beside at least one other column (ORMLITE041).
    /// </summary>
    public bool KeyGenerated { get; internal set; }

    /// <summary>Declares the sole key as produced by the database (an identity column).</summary>
    public EntityDescriptor GeneratedKey()
    {
        KeyGenerated = true;
        return this;
    }

    /// <summary>The row version column of optimistic concurrency, or null.</summary>
    public ColumnDescriptor? Version { get; private set; }

    /// <summary>
    /// Declares a mapped column as the row version. The generator declares it only on one non-nullable long property
    /// that is not a key (ORMLITE042).
    /// </summary>
    public EntityDescriptor RowVersion(string property)
    {
        Version = _columns.First(c => c.Property == property);
        return this;
    }

    /// <summary>
    /// The key column when the key has exactly one part, else null. ORML-264 (P3R2-F1): it is read from the validated
    /// <see cref="KeyColumns"/>, so every keyed path (get, delete, generated insert, graph, orphan and join metadata)
    /// refuses an invalid composite declaration in that one place.
    /// </summary>
    public ColumnDescriptor? SoleKey
    {
        get
        {
            var keys = KeyColumns;
            return keys.Count == 1 ? keys[0] : null;
        }
    }

    public string? SoftColumn => Soft is null ? null : Soft.Column;

    public IReadOnlyList<ColumnDescriptor> SetColumns =>
        Key is null ? [] : _columns.Where(c => !c.Key && c.Property != Soft?.Property
            && !ReferenceEquals(c, DiscriminatorDescriptor) && !ReferenceEquals(c, Version)).ToList();

    public IReadOnlyList<string> ColumnNames => _columns.Select(c => c.Column).ToArray();

    public string ColumnOf(string property)
    {
        foreach (var column in _columns)
            if (string.Equals(column.Property, property, StringComparison.Ordinal)) return column.Column;
        throw new InvalidOperationException(UnmappedProperty(ClrType, property));
    }

    public SoftDeleteMeta? ToSoftMeta()
    {
        if (Soft is null) return null;
        var liveOnly = _indexes.Where(i => i.LiveOnly && i.IsKey).Select(i => i.Columns.ToArray()).ToArray();
        return new SoftDeleteMeta(
            Soft.Property,
            liveOnly.Length == 0 ? null : liveOnly,
            Soft.TenantColumn,
            Soft.Platform,
            Soft.Unversioned.Count == 0 ? null : Soft.Unversioned.ToArray(),
            SoleKey?.Column,
            Soft.LabelColumn,
            Soft.Owners.Count == 0 ? null : Soft.Owners.ToArray(),
            Soft.Token,
            _columns.Select(c => new[] { c.Property, c.Column }).ToArray(),
            Soft.Pinned.Count == 0 ? null : Soft.Pinned.ToArray(),
            Soft.StatusColumns.Count == 0 ? null : Soft.StatusColumns.ToArray());
    }

    public RowHistoryTable? HistoryTable()
    {
        if (Soft is null || SoleKey is not { } key) return null;
        if (!Soft.Platform && Soft.TenantColumn is null) return null;
        return new RowHistoryTable(Table, key.Column, Soft.Column, Soft.Platform ? "" : Soft.TenantColumn!, Soft.Unversioned.ToArray())
        {
            Mode = Soft.Mode,
        };
    }

    private static string UnmappedProperty(string clrType, string property) =>
        clrType + " has no COLUMN for the property `" + property + "`. This map answered the "
        + "property's own NAME for anything it did not recognise, and every caller of it splices "
        + "the answer into a statement as a quoted identifier -- so an unmapped property became a "
        + "column that does not exist and the statement failed at RUNTIME, from the database, "
        + "naming a column nobody wrote. That is reachable in ordinary code when a property stops being a column and stays a property: "
        + "`Where(w => w.CreatedVia == ...)` still compiles and can no longer be translated. "
        + "A moved field is filtered through the Db.MovedField* markers, which take its document "
        + "key; a property that is not persisted at all is not a predicate this builder can "
        + "express.";
}
