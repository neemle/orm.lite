using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite;

/// <summary>
/// A value term over the columns of a table that a migration names as text (so it never binds to an entity class): a column,
/// a typed literal, or a function of terms. A term is built through the factories only and never accepts text meant for the
/// SQL, so the statement it makes carries a caller's text as a typed literal or as a quoted name, never as syntax. Terms are
/// immutable and equal when they stand for the same tree.
/// </summary>
public sealed class ColumnValue : IEquatable<ColumnValue>
{
    private readonly Node _node;

    internal ColumnValue(Node node) => _node = node;

    /// <summary>The column of the table the term is used with, written as a quoted name.</summary>
    /// <param name="name">The column's name: not empty, with no NUL character and no lone surrogate.</param>
    public static ColumnValue Column(string name) => new(new ColumnRef(Name(name, nameof(name))));

    /// <summary>
    /// A column of one of the sources of a select (<see cref="SelectSource"/>), qualified by the alias that source was given, written
    /// <c>alias."name"</c>. Where it stands outside a select source the engine refuses the qualifier, which is the engine's error.
    /// </summary>
    /// <param name="source">The alias the table was given in <see cref="SelectSource.From"/>, <see cref="SelectSource.InnerJoin"/> or
    /// <see cref="SelectSource.LeftJoin"/>: a plain name (letters, digits and underscore, not starting with a digit) that is not a reserved word.</param>
    /// <param name="name">The column's name: not empty, with no NUL character and no lone surrogate.</param>
    public static ColumnValue Column(string source, string name) =>
        new(new ColumnRef(Name(name, nameof(name)), new AliasRef(SelectSource.AliasOf(source, nameof(source)))));

    /// <summary>
    /// A new random uuid for each row the statement produces, as canonical lower-case text. PostgreSQL writes its native
    /// <c>gen_random_uuid()</c>; SQLite, which has no uuid function, builds a version-4 text from its core functions. A provider
    /// that cannot is refused by name (<see cref="Capability.GeneratedUuid"/>) before any statement runs.
    /// </summary>
    public static ColumnValue NewUuid() => new(new NewUuid());

    /// <summary>A text literal; any text a SQL literal can carry (no NUL character, no lone surrogate), quoted by the serializer.</summary>
    public static ColumnValue Text(string value) => new(new StringLit(Plain(value, nameof(value))));

    /// <summary>A whole-number literal.</summary>
    public static ColumnValue Integer(long value) => new(new IntLit(value));

    /// <summary>An exact decimal literal, written as a number with its digits and scale.</summary>
    public static ColumnValue Decimal(decimal value) => new(new DecimalLit(value));

    /// <summary>A true or false literal.</summary>
    public static ColumnValue Bool(bool value) => new(new BoolLit(value));

    /// <summary>A uuid literal, written as its canonical text.</summary>
    public static ColumnValue Uuid(Guid value) => new(DdlLiterals.Of(value));

    /// <summary>A moment literal, written as the library's moment text in UTC (an unspecified kind is read as UTC: the same digits, written with the Z).</summary>
    public static ColumnValue Timestamp(DateTime value) => new(DdlLiterals.Of(value));

    /// <summary>A moment literal, written as the library's moment text in UTC.</summary>
    public static ColumnValue Timestamp(DateTimeOffset value) => new(DdlLiterals.Of(value));

    /// <summary>The null literal; it is a term for a function, but a comparison with it is refused (use IsNull or IsNotNull).</summary>
    public static ColumnValue NullLiteral() => new(new NullLit());

    /// <summary>The provider's current moment.</summary>
    public static ColumnValue Now() => new(new ClockNow());

    /// <summary>The text of a term in lower case, as the provider folds it.</summary>
    public static ColumnValue Lower(ColumnValue value) => new(Function(Fn.Lower, [Operand(value, nameof(value))]));

    /// <summary>The length of a text term in characters.</summary>
    public static ColumnValue Length(ColumnValue value) => new(Function(Fn.Length, [Operand(value, nameof(value))]));

    /// <summary>The first of the terms that is not null; at least two are given.</summary>
    public static ColumnValue Coalesce(params ColumnValue[] terms)
    {
        if (terms is null) throw new ArgumentNullException(nameof(terms));
        if (terms.Length < 2) throw new ArgumentException("coalesce takes at least two terms.", nameof(terms));
        var nodes = new Node[terms.Length];
        for (var i = 0; i < terms.Length; i++) nodes[i] = Operand(terms[i], nameof(terms) + "[" + i + "]");
        return new ColumnValue(Function(Fn.Coalesce, nodes));
    }

    /// <summary>One member of a document column, read in the order its value is compared in (as an index term over it is).</summary>
    public static ColumnValue JsonKeyValue(string column, JsonKey key, JsonValueOrder order = JsonValueOrder.Text)
    {
        var name = Name(column, nameof(column));
        if (key.Equals(default)) throw new ArgumentException("the key was never constructed: it is default and carries no key.", nameof(key));
        if (DdlLiterals.TextDefect(key.Name) is { } defect)
            throw new ArgumentException("the key holds " + defect + "; remove it from the key.", nameof(key));
        if (!Enum.IsDefined(order)) throw new ArgumentException("the order is not a JsonValueOrder.", nameof(order));
        return new ColumnValue(new Comparable(new JsonKeyText(new ColumnRef(name), new StringLit(key.Name)), order));
    }

    /// <summary>The tree the term stands for, for a node-level API; it is built here, never taken from a caller.</summary>
    public Node ToNode() => _node;

    /// <inheritdoc />
    public bool Equals(ColumnValue? other) => other is not null && _node.Equals(other._node);

    /// <inheritdoc />
    public override bool Equals(object? obj) => obj is ColumnValue other && Equals(other);

    /// <inheritdoc />
    public override int GetHashCode() => _node.GetHashCode();

    /// <inheritdoc />
    public override string ToString() => _node.ToString();

    // A term that is given: null is refused by the name of the argument, with its position when it is one of a list.
    internal static Node Operand(ColumnValue? value, string argument) =>
        (value ?? throw new ArgumentNullException(argument)).ToNode();

    // A term compared with another or listed among values: given, and not the null literal, which no comparison can match
    // (a test for the absence of a value is IsNull or IsNotNull).
    internal static Node Comparand(ColumnValue? value, string argument)
    {
        var node = Operand(value, argument);
        return node is NullLit
            ? throw new ArgumentException("the null literal is never equal to anything; use IsNull or IsNotNull to test for it.", argument)
            : node;
    }

    // A column or table name written as a quoted name: given, not blank, and a text a SQL name can carry.
    internal static string Name(string? name, string argument)
    {
        if (name is null) throw new ArgumentNullException(argument);
        if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("the name is empty or blank.", argument);
        return Plain(name, argument);
    }

    // A text a SQL literal or a quoted name can carry.
    private static string Plain(string? text, string argument)
    {
        if (text is null) throw new ArgumentNullException(argument, "a text is required; for the null value use NullLiteral.");
        return DdlLiterals.TextDefect(text) is { } defect
            ? throw new ArgumentException("the text holds " + defect + "; remove it from the text.", argument)
            : text;
    }

    private static Call Function(Fn function, Node[] arguments) => new(function, NodeList.Of(arguments));
}
