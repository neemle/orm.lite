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
        if (DdlLiterals.TextDefect(key) is { } defect)
            throw new ArgumentException($"the JSON key of an index term holds {defect}; remove it from the key.", nameof(key));
        if (!Enum.IsDefined(order))
            throw new ArgumentOutOfRangeException(nameof(order), order, "the order is not one of the JsonValueOrder members.");
        return new IndexTerm(column) { JsonKey = key, JsonOrder = order };
    }

    /// <summary>The JSON member name this term reads, or null for a term over a column.</summary>
    public string? JsonKey { get; internal init; }

    /// <summary>How the JSON member is read; Text unless the term was made with a Number or Boolean order.</summary>
    public JsonValueOrder JsonOrder { get; internal init; }

    public static IndexTerm Asc(string column) => new(column);

    public static IndexTerm Desc(string column) => new(column, true);

    public static IndexTerm LowerOf(string column) => new(column, Lower: true);

    public static implicit operator IndexTerm(string column) => new(column);

    public IndexTerm NullsFirst() => this with { Nulls = NullsPlacement.First };

    public IndexTerm NullsLast() => this with { Nulls = NullsPlacement.Last };

    public IndexTerm Collate(string collation) => this with { Collation = collation };

    public bool IsKey => Collation is null && !Lower && JsonKey is null;

    public Node ToNode()
    {
        Node operand = JsonKey is null ? new ColumnRef(Column) : JsonRead();
        if (Lower) operand = new Call(Fn.Lower, [operand]);
        return Descending || Nulls != NullsPlacement.Unspecified || Collation is not null
            ? new OrderTerm(operand, Descending, Nulls, Collation)
            : operand;
    }

    // The identity names the term in the index-set hash and in an index's shape, where terms are joined by "," between "|"
    // and a term's own parts by ":". Every free-text part (the column, the collation, the JSON key) is written with the
    // four characters that carry the structure escaped, so no part can close itself and read as the next one: two
    // different terms never share an identity. A part without those characters is written as it always was.
    public string Identity => string.Join(
        ":", Escaped(Column), Lower ? "lowered" : "plain", Descending ? "desc" : "asc", Nulls, Escaped(Collation))
        + (JsonKey is null
            ? ""
            : ":json:" + JsonOrder + ":" + JsonKey.Length.ToString(System.Globalization.CultureInfo.InvariantCulture) + ":" + Escaped(JsonKey));

    private static string Escaped(string? part) => (part ?? "")
        .Replace("\\", "\\\\", StringComparison.Ordinal)
        .Replace(":", "\\:", StringComparison.Ordinal)
        .Replace(",", "\\,", StringComparison.Ordinal)
        .Replace("|", "\\|", StringComparison.Ordinal);

    private Node JsonRead()
    {
        if (JsonOrder != JsonValueOrder.Text && (Lower || Collation is not null))
            throw new ArgumentException(
                $"the JSON key '{JsonKey}' of column '{Column}' is read as a {JsonOrder.ToString().ToLowerInvariant()}, which has no text to lower or collate; "
                + "use the Text order for a lowered or collated term.",
                nameof(Column));
        Node read = new JsonKeyText(new ColumnRef(Column), new StringLit(JsonKey!));
        return JsonOrder == JsonValueOrder.Text ? read : new Comparable(read, JsonOrder);
    }
}
