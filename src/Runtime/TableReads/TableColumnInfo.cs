namespace Neemle.OrmLite;

/// <summary>The CLR kind of the values a column of a table read holds (<see cref="TableColumnInfo.Kind"/>); new kinds are appended.</summary>
public enum TableValueKind
{
    /// <summary>A <see cref="string"/>.</summary>
    Text,

    /// <summary>A <see cref="short"/>.</summary>
    Int16,

    /// <summary>An <see cref="int"/>.</summary>
    Int32,

    /// <summary>A <see cref="long"/>.</summary>
    Int64,

    /// <summary>A <see cref="float"/>.</summary>
    Single,

    /// <summary>A <see cref="double"/>.</summary>
    Double,

    /// <summary>An exact <see cref="decimal"/>.</summary>
    Decimal,

    /// <summary>A <see cref="bool"/>.</summary>
    Boolean,

    /// <summary>A <see cref="Guid"/>.</summary>
    Uuid,

    /// <summary>A <see cref="DateOnly"/>.</summary>
    Date,

    /// <summary>A <see cref="DateTime"/>.</summary>
    Timestamp,

    /// <summary>A <see cref="Jsonb"/> document.</summary>
    Json,

    /// <summary>A <see cref="T:byte[]"/>.</summary>
    Bytes,
}

/// <summary>One column of a table read, as the catalogue of the provider reports it.</summary>
public sealed class TableColumnInfo
{
    internal TableColumnInfo(string name, string nativeType, bool nullable, TableValueKind kind)
    {
        Name = name;
        NativeType = nativeType;
        Nullable = nullable;
        Kind = kind;
    }

    /// <summary>The column's name, spelled as the catalogue spells it.</summary>
    public string Name { get; }

    /// <summary>The declared type, as the provider's catalogue reports it.</summary>
    public string NativeType { get; }

    /// <summary>True when the column may hold NULL.</summary>
    public bool Nullable { get; }

    /// <summary>The CLR kind of the column's values (a NULL is always null).</summary>
    public TableValueKind Kind { get; }
}
