namespace Neemle.OrmLite.Nodes;

public sealed record AnyOf(Node Operand, Node Values) : Node
{
    public override IReadOnlyList<Capability> Requires() => [Capability.ArrayParameter];

    public override IReadOnlyList<Node> Children() => [Operand, Values];

    public override void Accept(INodeVisitor visitor) => visitor.Visit(this);
}

public sealed record NullSafeEquals(Node Left, Node Right) : Node
{
    public override IReadOnlyList<Capability> Requires() => [Capability.NullSafeEquality];

    public override IReadOnlyList<Node> Children() => [Left, Right];

    public override void Accept(INodeVisitor visitor) => visitor.Visit(this);
}

public sealed record Comparable(Node Operand, JsonValueOrder Order) : Node
{
    public override IReadOnlyList<Capability> Requires() => [Capability.JsonDocument];

    public override IReadOnlyList<Node> Children() => [Operand];

    public override void Accept(INodeVisitor visitor) => visitor.Visit(this);
}

public sealed record JsonKeyText(Node Document, Node Key) : Node
{
    public override IReadOnlyList<Capability> Requires() => [Capability.JsonDocument];

    public override IReadOnlyList<Node> Children() => [Document, Key];

    public override void Accept(INodeVisitor visitor) => visitor.Visit(this);
}

public sealed record JsonKeyExists(Node Document, Node Key) : Node
{
    public override IReadOnlyList<Capability> Requires() => [Capability.JsonDocument];

    public override IReadOnlyList<Node> Children() => [Document, Key];

    public override void Accept(INodeVisitor visitor) => visitor.Visit(this);
}

public sealed record JsonArrayContainsString(Node Document, Node Key, Node Value) : Node
{
    public override IReadOnlyList<Capability> Requires() => [Capability.JsonDocument];

    public override IReadOnlyList<Node> Children() => [Document, Key, Value];

    public override void Accept(INodeVisitor visitor) => visitor.Visit(this);
}

public sealed record JsonArrayContainsAny(Node Document, Node Key, NodeList Values) : Node
{
    public override IReadOnlyList<Capability> Requires() => [Capability.JsonDocument];

    public override IReadOnlyList<Node> Children() => [Document, Key, .. Values];

    public override void Accept(INodeVisitor visitor) => visitor.Visit(this);
}

public sealed record OptionRank(NodeList Options, Node Needle) : Node
{
    public override IReadOnlyList<Capability> Requires() => [Capability.JsonDocument];

    public override IReadOnlyList<Node> Children() => [.. Options, Needle];

    public override void Accept(INodeVisitor visitor) => visitor.Visit(this);
}

public sealed record MovedNumberOrEpochMillis(Node Document, Node Key, Node Timestamp) : Node
{
    public override IReadOnlyList<Capability> Requires() => [Capability.JsonDocument];

    public override IReadOnlyList<Node> Children() => [Document, Key, Timestamp];

    public override void Accept(INodeVisitor visitor) => visitor.Visit(this);
}

/// <summary>
/// One custom field read out of a custom-fields document (ORML-311), by the JSON kind it must be: another stored kind, an
/// absent key and JSON null read as SQL NULL. The field name is written as a quoted literal and never as a parameter, so
/// the text equals the custom-field index expression of ORML-312 by construction; the grammar of the name
/// ([A-Za-z_][A-Za-z0-9_]{0,62}) holds no character that could close the literal, and every way to build the node (the
/// constructor and a with-expression alike) checks it, so no instance carries a name outside it.
/// </summary>
public sealed record CustomFieldRead : Node
{
    private readonly string _field = "";

    private readonly Node _document = null!;

    public CustomFieldRead(Node document, string field, CustomFieldKind kind)
    {
        Document = document;
        Field = field;
        Kind = kind;
    }

    public Node Document
    {
        get => _document;
        init => _document = value ?? throw new ArgumentNullException(nameof(Document));
    }

    public string Field
    {
        get => _field;
        init => _field = CustomFieldNames.Require(value, nameof(Field));
    }

    public CustomFieldKind Kind { get; init; }

    public override IReadOnlyList<Capability> Requires() => [Capability.JsonDocument];

    public override IReadOnlyList<Node> Children() => [Document];

    public override void Accept(INodeVisitor visitor) => visitor.Visit(this);
}

/// <summary>
/// The value side of a custom-field comparison (ORML-311): a bound canonical text (a Param) converted to the comparable
/// domain of the read of the same kind (numeric, boolean, or an instant).
/// </summary>
public sealed record CustomFieldOperand(Node Text, CustomFieldKind Kind) : Node
{
    public override IReadOnlyList<Capability> Requires() => [Capability.JsonDocument];

    public override IReadOnlyList<Node> Children() => [Text];

    public override void Accept(INodeVisitor visitor) => visitor.Visit(this);
}
