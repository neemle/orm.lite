using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite;

public readonly record struct IndexTerm(
    string Column,
    bool Descending = false,
    NullsPlacement Nulls = NullsPlacement.Unspecified,
    string? Collation = null,
    bool Lower = false)
{
    public static IndexTerm Of(string column, bool descending, NullsPlacement nulls, string? collation, bool lower) =>
        new(column, descending, nulls, collation, lower);

    /// <summary>
    /// A term over one member of a JSON document column: the same read the query layer renders for a literal key, so a
    /// query that filters on that key can use the index. The key is always written as a quoted literal. A Number or
    /// Boolean <paramref name="order"/> indexes the key read as a number or a flag (a provider that cannot refuses it
    /// by capability, TypedJsonKeyIndex). The empty key is a valid member name.
    /// </summary>
    public static IndexTerm JsonKeyOf(string column, string key, JsonValueOrder order = JsonValueOrder.Text)
    {
        ArgumentException.ThrowIfNullOrEmpty(column);
        ArgumentNullException.ThrowIfNull(key);
        if (TextDefects.Of(key) is { } defect)
            throw new ArgumentException($"the JSON key of an index term holds {defect}; remove it from the key.", nameof(key));
        if (!Enum.IsDefined(order))
            throw new ArgumentOutOfRangeException(nameof(order), order, "the order is not one of the JsonValueOrder members.");
        return new IndexTerm(column) { JsonKey = key, JsonOrder = order };
    }

    /// <summary>The JSON member name this term reads, or null for a term over a column.</summary>
    public string? JsonKey { get; internal init; }

    /// <summary>How the JSON member is read; Text unless the term was made with a Number or Boolean order.</summary>
    public JsonValueOrder JsonOrder { get; internal init; }

    /// <summary>
    /// A term over one custom field (ORML-310) of an entity: the same read the query layer renders for
    /// <c>Db.CustomField&lt;T&gt;</c> with that name, so a query that compares or orders by the field can use the index. The
    /// descriptor names the hidden custom-fields column; <typeparamref name="T"/> is the comparison type of the query
    /// (the nine comparable types and the nullable form of each) and decides how the field is read. The name is always
    /// written as a quoted literal, and it is checked against the custom field name grammar. A provider that cannot index
    /// that read refuses it by capability (a DateTimeOffset field on PostgreSQL, TypedJsonKeyIndex). The term is not tied to a
    /// table: the table is the one the index is created on, and the builder does not check it is the entity's.
    /// </summary>
    public static IndexTerm CustomFieldOf<T>(EntityDescriptor entity, string name, bool descending = false)
    {
        ArgumentNullException.ThrowIfNull(entity);
        var field = CustomFieldNames.Require(name);
        var kind = CustomFieldKinds.Of(typeof(T)) ?? throw new NotSupportedException(
            $"a custom field index cannot read the type {typeof(T).Name}. The comparable types are "
            + $"{string.Join(", ", CustomFieldKinds.ComparableNames)}, and the nullable form of each.");
        var columns = entity.CustomFieldsColumns();
        if (columns.Length == 0)
            throw new ArgumentException(
                $"the entity '{entity.ClrType}' has no custom fields column: describe it with a JsonColumn(property, CustomFields.Writer).",
                nameof(entity));
        if (columns.Length > 1)
            throw new ArgumentException(
                $"the entity '{entity.ClrType}' describes {columns.Length} custom fields columns ({string.Join(", ", columns)}): "
                + "an entity has one custom fields bag, and the term cannot tell which of them a query reads. "
                + "Describe the writer on one column only.",
                nameof(entity));
        return new IndexTerm(columns[0], descending) { CustomFieldName = field, CustomFieldKind = kind };
    }

    /// <summary>The custom field name this term reads, or null for a term that is not over a custom field.</summary>
    public string? CustomFieldName { get; internal init; }

    /// <summary>How the custom field is read; null for a term that is not over a custom field.</summary>
    internal CustomFieldKind? CustomFieldKind { get; init; }

    public static IndexTerm Asc(string column) => new(column);

    public static IndexTerm Desc(string column) => new(column, true);

    public static IndexTerm LowerOf(string column) => new(column, Lower: true);

    public static implicit operator IndexTerm(string column) => new(column);

    public IndexTerm NullsFirst() => this with { Nulls = NullsPlacement.First };

    public IndexTerm NullsLast() => this with { Nulls = NullsPlacement.Last };

    /// <summary>
    /// The term with a collation. A term over a Number or Boolean JSON key and a term over a custom field read a typed
    /// value that has no text to collate, so the call is refused here, by the argument, where the stack points at the
    /// cause; a null collation clears the collation and is never refused.
    /// </summary>
    public IndexTerm Collate(string collation)
    {
        if (collation is not null)
            RefuseTextOnTypedRead(nameof(collation));
        return this with { Collation = collation };
    }

    public bool IsKey => Collation is null && !Lower && JsonKey is null && CustomFieldName is null;

    public Node ToNode()
    {
        if (Lower || Collation is not null)
            RefuseTextOnTypedRead(Lower ? nameof(Lower) : nameof(Collation));
        Node operand = CustomFieldName is not null ? CustomFieldRead() : JsonKey is null ? new ColumnRef(Column) : JsonRead();
        if (Lower) operand = new Call(Fn.Lower, [operand]);
        return Descending || Nulls != NullsPlacement.Unspecified || Collation is not null
            ? new OrderTerm(operand, Descending, Nulls, Collation)
            : operand;
    }

    // The identity names the term in the index-set hash and in an index's shape, where terms are joined by "," between "|"
    // and a term's own parts by ":". Every free-text part (the column, the collation, the JSON key) is written with the
    // four characters that carry the structure escaped (IdentityText), so no part can close itself and read as the next
    // one: two different terms never share an identity. A part without those characters is written as it always was.
    // The empty collation is a different term from no collation (ORML-435, F3), so it is written as EmptyCollation, a
    // backslash and a zero, which the escape never produces: it writes a backslash only before a backslash or one of
    // the structural characters.
    public string Identity => string.Join(
        ":", Escaped(Column), Lower ? "lowered" : "plain", Descending ? "desc" : "asc", Nulls,
        Collation is "" ? EmptyCollation : Escaped(Collation))
        + (JsonKey is null ? "" : ":json:" + JsonOrder + ":" + Counted(JsonKey))
        + (CustomFieldName is null ? "" : ":cf:" + CustomFieldKind + ":" + Counted(CustomFieldName));

    private const string EmptyCollation = "\\0";

    private static string Escaped(string? part) => IdentityText.Escaped(part, IdentityText.TermStructure);

    private static string Counted(string part) =>
        part.Length.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" + Escaped(part);

    private Node JsonRead()
    {
        Node read = new JsonKeyText(new ColumnRef(Column), new StringLit(JsonKey!));
        return JsonOrder == JsonValueOrder.Text ? read : new Comparable(read, JsonOrder);
    }

    // The one rule, written once: a Number or Boolean JSON key and a custom field read a typed value with no text to
    // lower or collate. Collate calls it early, at the call that completes the combination; ToNode calls it as the
    // backstop for a term a with-expression built (Lower and Collation are positional members it sets).
    private void RefuseTextOnTypedRead(string parameter)
    {
        if (JsonKey is not null && JsonOrder != JsonValueOrder.Text)
            throw JsonTextRefusal(parameter);
        if (CustomFieldName is not null)
            throw CustomFieldTextRefusal(parameter);
    }

    private ArgumentException JsonTextRefusal(string parameter) => new(
        $"the JSON key '{JsonKey}' of column '{Column}' is read as a {JsonOrder.ToString().ToLowerInvariant()}, "
        + "which has no text to lower or collate; use the Text order for a lowered or collated term.",
        parameter);

    private ArgumentException CustomFieldTextRefusal(string parameter) => new(
        $"the custom field '{CustomFieldName}' is read as a typed value that carries its own comparison, so it has no "
        + "text to lower or collate; an index with another collation would not match the query.",
        parameter);

    // The node of the query marker (ORML-311), not a second rendering of it: the same record written by the same serializer
    // arm, so the index expression equals the query expression. A lowered or collated read would not match the query's own.
    private Node CustomFieldRead() =>
        new CustomFieldRead(new ColumnRef(Column), CustomFieldName!, CustomFieldKind!.Value);
}
