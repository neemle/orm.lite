namespace Neemle.OrmLite;

/// <summary>What an inverted index searches by: the operator class names the kind of search the index answers.</summary>
public enum InvertedOperatorClass
{
    /// <summary>Containment inside a JSON document (does the document hold this path and value).</summary>
    JsonPathContainment,

    /// <summary>Similarity and substring search over text, by its trigrams.</summary>
    TrigramText,
}

/// <summary>
/// How an index is organised. The default value is the ordinary ordered (b-tree) index every provider has; an
/// inverted index answers containment and text search and is written with <see cref="Inverted"/>.
/// </summary>
public readonly record struct IndexMethod
{
    /// <summary>The ordinary ordered index; <c>default(IndexMethod)</c> is the same value.</summary>
    public static IndexMethod BTree => default;

    /// <summary>An inverted index whose terms are searched by <paramref name="operatorClass"/>.</summary>
    public static IndexMethod Inverted(InvertedOperatorClass operatorClass)
    {
        if (!Enum.IsDefined(operatorClass))
            throw new ArgumentOutOfRangeException(
                nameof(operatorClass), operatorClass, "the operator class is not one of the InvertedOperatorClass members.");
        return new IndexMethod { OperatorClass = operatorClass };
    }

    /// <summary>True for an inverted index, false for the ordinary ordered one.</summary>
    public bool IsInverted => OperatorClass is not null;

    /// <summary>The operator class of an inverted index; null for the ordinary ordered one.</summary>
    public InvertedOperatorClass? OperatorClass { get; private init; }
}
