namespace Neemle.OrmLite.Nodes;

public enum ColumnType
{
    Uuid,
    Text,
    Int32,
    Int64,
    Bool,
    Double,
    Decimal,
    Timestamp,
    Date,
    Json,
}

public enum ReferentialAction
{
    NoAction,
    Restrict,
    Cascade,
    SetNull,
}

public enum OpClass
{
    Reversible,
    Lossy,
    Unknown,
}

public enum SessionLockOp
{
    Wait,
    TryAcquire,
    Release,
}

public sealed record TypeRef(ColumnType Kind, int Precision = 0, int Scale = 0) : Leaf
{
    public override IReadOnlyList<Capability> Requires() =>
        Kind switch
        {
            ColumnType.Json => [Capability.JsonDocument],
            ColumnType.Decimal => [Capability.ExactDecimal],
            _ => [],
        };

    public override void Accept(INodeVisitor visitor) => visitor.Visit(this);
}

public sealed record RawSql(string? ProviderId, string Text) : Leaf
{
    public override void Accept(INodeVisitor visitor) => visitor.Visit(this);
}

public sealed record BareLit(string Text, bool ExactDecimal = false) : Leaf
{
    public override void Accept(INodeVisitor visitor) => visitor.Visit(this);
}

public sealed record NamedParam(string Parameter, object? Value) : Leaf
{
    public bool Equals(NamedParam? other) =>
        other is not null && Parameter == other.Parameter && ParamValues.AreEqual(Value, other.Value);

    public override int GetHashCode() => HashCode.Combine(Parameter, ParamValues.HashOf(Value));

    public override void Accept(INodeVisitor visitor) => visitor.Visit(this);
}

public sealed record ColumnDef(string Column, Node Type, bool Nullable = true, bool PrimaryKey = false, Node? Default = null) : Node
{
    /// <summary>
    /// ORML-120: the database produces the value of this int or long primary key on insert; each provider spells its
    /// native identity column.
    /// </summary>
    public bool Generated { get; init; }

    /// <summary>
    /// ORML-281: the named CHECK clause written after this column's other clauses (<c>CONSTRAINT name CHECK (predicate)</c>), or null.
    /// A column the schema diff reads from an entity never carries one.
    /// </summary>
    public CheckDef? Check { get; init; }

    public override IReadOnlyList<Node> Children() => Slots(Type, Default, Check);

    public override void Accept(INodeVisitor visitor) => visitor.Visit(this);
}

public sealed record ForeignKeyDef(
    string Constraint,
    NodeList Columns,
    string ReferencedTable,
    NodeList ReferencedColumns,
    ReferentialAction? OnDelete = null,
    ReferentialAction? OnUpdate = null) : Node
{
    public override IReadOnlyList<Node> Children() => [.. Columns, .. ReferencedColumns];

    public override void Accept(INodeVisitor visitor) => visitor.Visit(this);
}

public sealed record CreateTable(string Table, NodeList Columns, NodeList? Constraints = null) : Node
{
    public override IReadOnlyList<Node> Children() => [.. Columns, .. Constraints ?? NodeList.Empty];

    public override void Accept(INodeVisitor visitor) => visitor.Visit(this);
}

public sealed record DropTable(string Table) : Leaf
{
    public override void Accept(INodeVisitor visitor) => visitor.Visit(this);
}

public sealed record AddColumn(string Table, ColumnDef Column, bool IfNotExists = true) : Node
{
    public override IReadOnlyList<Node> Children() => [Column];

    public override void Accept(INodeVisitor visitor) => visitor.Visit(this);
}

public sealed record DropColumn(string Table, string Column, bool IfExists = true) : Leaf
{
    public override void Accept(INodeVisitor visitor) => visitor.Visit(this);
}

public sealed record RenameColumn(string Table, string From, string To) : Leaf
{
    public override void Accept(INodeVisitor visitor) => visitor.Visit(this);
}

public sealed record RenameTable(string From, string To) : Leaf
{
    public override void Accept(INodeVisitor visitor) => visitor.Visit(this);
}

public sealed record CreateIndex(string Index, string Table, NodeList Terms, bool Unique = false, Where? Where = null) : Node
{
    // How the index is organised; an init property so that the positional list stays as it is. The default is the b-tree.
    public IndexMethod Method { get; init; }

    public override IReadOnlyList<Capability> Requires()
    {
        var needs = new List<Capability>();
        if (Where is not null) needs.Add(Capability.PartialIndex);
        if (Terms.OfType<OrderTerm>().Any(t => t.Nulls != NullsPlacement.Unspecified)) needs.Add(Capability.IndexNullsOrdering);
        if (Terms.OfType<OrderTerm>().Any(t => t.Collation is not null)) needs.Add(Capability.IndexCollation);
        if (Terms.Any(IsExpression)) needs.Add(Capability.IndexExpression);
        if (Terms.Any(IsTypedJsonKey)) needs.Add(Capability.TypedJsonKeyIndex);
        if (Method.IsInverted) needs.Add(Capability.InvertedIndex);
        return needs;
    }

    // What no provider can build from this node, said by name so that the unit is refused before any statement of it runs
    // (DdlCompiler.Check, and the builder when it makes the node). Null when the node is buildable. An inverted index
    // cannot enforce uniqueness, and the JSON path class indexes a JSON value: a term that reads text (a JSON member read,
    // a number or flag read, a function of one) is not one. An index with no term at all is refused first: the engine would
    // answer CREATE INDEX ... () with a syntax error in the middle of a unit.
    internal string? Refusal()
    {
        if (Terms.Count == 0) return "has no term, and an index needs at least one (a column or an expression).";
        if (!Method.IsInverted) return null;
        if (Unique) return "is unique and inverted, and an inverted index cannot enforce uniqueness; make it a plain index or drop the method.";
        return Method.OperatorClass == InvertedOperatorClass.JsonPathContainment && Terms.Any(ReadsText)
            ? "uses the JSON path class over a term that reads text (a JSON member read or a function of a column), and that class indexes a JSON value; "
              + "index the JSON column itself, or use the trigram class for text."
            : null;
    }

    private static bool ReadsText(Node term) => (term is OrderTerm order ? order.Operand : term) is not ColumnRef;

    private static bool IsExpression(Node term) => (term is OrderTerm order ? order.Operand : term) is Call or JsonKeyText or Comparable or CustomFieldRead;

    private static bool IsTypedJsonKey(Node term) =>
        (term is OrderTerm order ? order.Operand : term) is Comparable { Order: not JsonValueOrder.Text }
            or CustomFieldRead { Kind: CustomFieldKind.Instant };

    public override IReadOnlyList<Node> Children() => [.. Terms, .. Slots(Where)];

    public override void Accept(INodeVisitor visitor) => visitor.Visit(this);
}

public sealed record DropIndex(string Index, bool IfExists = true) : Leaf
{
    public override void Accept(INodeVisitor visitor) => visitor.Visit(this);
}

public sealed record CreateSequence(string Sequence, long Start = 1, long Increment = 1, bool IfNotExists = true) : Leaf
{
    public override IReadOnlyList<Capability> Requires() => [Capability.Sequence];

    public override void Accept(INodeVisitor visitor) => visitor.Visit(this);
}

public sealed record DropSequence(string Sequence, bool IfExists = true) : Leaf
{
    // ORML-388: set on the derived inverse of a CreateSequence that skips a sequence which is already there. A
    // migration unit that knows the version of its migration (PostgreSQL) drops the sequence only when it carries the
    // marker that version's own guarded create wrote, and leaves any other sequence; a drop the caller writes leaves
    // this false and drops unconditionally. Rendered outside such a unit the node is the plain drop.
    public bool OnlyIfCreated { get; init; }

    public override IReadOnlyList<Capability> Requires() => [Capability.Sequence];

    public override void Accept(INodeVisitor visitor) => visitor.Visit(this);
}

public sealed record CreateView(string View, Select Query, bool Replace = false) : Node
{
    // A materialized view stores its rows; they change only when a RefreshMaterializedView runs.
    public bool Materialized { get; init; }

    public override IReadOnlyList<Capability> Requires() =>
        Materialized ? [Capability.ObjectMarker, Capability.MaterializedView] : [Capability.ObjectMarker];

    public override IReadOnlyList<Node> Children() => [Query];

    public override void Accept(INodeVisitor visitor) => visitor.Visit(this);
}

public sealed record DropView(string View, bool IfExists = true) : Leaf
{
    public bool Materialized { get; init; }

    public override IReadOnlyList<Capability> Requires() =>
        Materialized ? [Capability.MaterializedView] : [];

    public override void Accept(INodeVisitor visitor) => visitor.Visit(this);
}

public sealed record AddForeignKey(
    string Constraint,
    string Table,
    NodeList Columns,
    string ReferencedTable,
    NodeList ReferencedColumns,
    ReferentialAction? OnDelete = null,
    ReferentialAction? OnUpdate = null) : Node
{
    // ORML-277: when set, the key is added only if the table holds no constraint of that name, which the migration
    // planner reads from the catalogue; the node has no static statement.
    public bool IfNotExists { get; init; }

    public override IReadOnlyList<Capability> Requires() =>
        IfNotExists ? [Capability.AlterConstraint, Capability.CatalogGuard] : [Capability.AlterConstraint];

    public override IReadOnlyList<Node> Children() => [.. Columns, .. ReferencedColumns];

    public override void Accept(INodeVisitor visitor) => visitor.Visit(this);
}

public sealed record DropForeignKey(string Constraint, string Table) : Leaf
{
    // ORML-277: when set, a constraint that is absent is no error. The bare form stays strict.
    public bool IfExists { get; init; }

    public override IReadOnlyList<Capability> Requires() => [Capability.AlterConstraint];

    public override void Accept(INodeVisitor visitor) => visitor.Visit(this);
}

// ORML-277: drops a named constraint of any kind (primary key, foreign key, unique, check) from a table.
public sealed record DropConstraint(string Table, string Constraint, bool IfExists = false) : Leaf
{
    // ORML-286: when set, only a constraint of that kind is dropped: a constraint of another kind that carries the name is
    // refused by name, before any change. Null is the drop of any kind that the node always had.
    public CatalogConstraintKind? OnlyKind { get; init; }

    public override IReadOnlyList<Capability> Requires() => [Capability.AlterConstraint];

    public override void Accept(INodeVisitor visitor) => visitor.Visit(this);
}

// ORML-286: a named table-level constraint, written inside CreateTable.Constraints or added to an existing table with
// AddConstraint. The abstract base the one shared add, planner and rule arms key on; ForeignKeyDef and TablePrimaryKey keep their own
// shapes (the primary key has no name).
public abstract record TableConstraintDef : Node
{
    public abstract string Constraint { get; init; }

    public abstract CatalogConstraintKind Kind { get; }
}

// ORML-286: CONSTRAINT <name> UNIQUE (<columns>): rows that repeat the whole tuple are refused; a tuple with a NULL in any column repeats freely.
public sealed record UniqueDef(string Constraint, NodeList Columns) : TableConstraintDef
{
    public override CatalogConstraintKind Kind => CatalogConstraintKind.Unique;

    public override IReadOnlyList<Node> Children() => [.. Columns];

    public override void Accept(INodeVisitor visitor) => visitor.Visit(this);
}

// ORML-281: CONSTRAINT <name> CHECK (<predicate>): a row is refused when the predicate is false; a NULL result passes. Written inside
// CreateTable.Constraints, after a column (ColumnDef.Check) or added to an existing table with AddConstraint.
public sealed record CheckDef(string Constraint, Node Predicate) : TableConstraintDef
{
    public override CatalogConstraintKind Kind => CatalogConstraintKind.Check;

    public override IReadOnlyList<Node> Children() => [Predicate];

    public override void Accept(INodeVisitor visitor) => visitor.Visit(this);
}

// ORML-286: adds a named table-level constraint to an existing table. With IfNotExists it is added only when the table holds no
// constraint of that name, of any kind, which the migration planner reads from the catalogue; the node has no static statement.
public sealed record AddConstraint(string Table, TableConstraintDef Definition) : Node
{
    public bool IfNotExists { get; init; }

    public override IReadOnlyList<Capability> Requires() =>
        IfNotExists ? [Capability.AlterConstraint, Capability.CatalogGuard] : [Capability.AlterConstraint];

    public override IReadOnlyList<Node> Children() => [Definition];

    public override void Accept(INodeVisitor visitor) => visitor.Visit(this);
}

public sealed record DataRow(NodeList Values) : Node
{
    public override IReadOnlyList<Node> Children() => [.. Values];

    public override void Accept(INodeVisitor visitor) => visitor.Visit(this);
}

public sealed record InsertData(string Table, NodeList Columns, NodeList Rows) : Node
{
    public override IReadOnlyList<Node> Children() => [.. Columns, .. Rows];

    public override void Accept(INodeVisitor visitor) => visitor.Visit(this);
}

// ORML-285: INSERT ... SELECT of a migration. The source is the existing Select node (FROM with an alias, inner and left joins,
// the projection, the filter, DISTINCT), so one renderer writes every select; Columns holds the target's ColumnRef nodes and
// Conflict, when present, is the do-nothing clause on a column-list key (it needs Upsert).
public sealed record InsertSelect(string Table, NodeList Columns, Select Source, Conflict? Conflict = null) : Node
{
    public override IReadOnlyList<Node> Children() => [.. Columns, Source, .. Slots(Conflict)];

    public override void Accept(INodeVisitor visitor) => visitor.Visit(this);
}

public sealed record DeleteData(string Table, string Column, NodeList Values) : Node
{
    public override IReadOnlyList<Node> Children() => [.. Values];

    public override void Accept(INodeVisitor visitor) => visitor.Visit(this);
}

// ORML-284: a set-based UPDATE of a migration. The filter is a required slot (a node with no filter cannot be built); the
// all-rows form is the explicit always-true predicate. Each assignment reads the row as it was before the statement.
public sealed record UpdateData(string Table, NodeList Assignments, Node Where) : Node
{
    public override IReadOnlyList<Node> Children() => [.. Assignments, Where];

    public override void Accept(INodeVisitor visitor) => visitor.Visit(this);
}

// ORML-284: a DELETE of a migration whose filter is a predicate. It is its own node because DeleteData(Table, Column,
// Values) is the IN-list form the runner and the SQLite marker code build, and that shape must not change.
public sealed record DeleteDataWhere(string Table, Node Where) : Node
{
    public override IReadOnlyList<Node> Children() => [Where];

    public override void Accept(INodeVisitor visitor) => visitor.Visit(this);
}

/// <summary>
/// Converts the delete action of a foreign key to <see cref="Target"/> (or back to <see cref="Restore"/>). The key
/// keeps the update action it has; <see cref="OnUpdate"/> is validated by <c>ForeignKeyActionDdl</c> and ignored when
/// the key exists, and when it is absent too. A key the rewrite cannot write faithfully (MATCH FULL, DEFERRABLE, NOT
/// VALID on PostgreSQL, ON UPDATE SET DEFAULT) is refused by name before it is touched.
/// </summary>
public sealed record ConvertForeignKeyAction(
    string Table,
    string Constraint,
    NodeList Columns,
    string ReferencedTable,
    NodeList ReferencedColumns,
    ReferentialAction Target,
    ReferentialAction Restore,
    ReferentialAction OnUpdate) : Node
{
    public override IReadOnlyList<Capability> Requires() => [Capability.AlterConstraint];

    public override IReadOnlyList<Node> Children() => [.. Columns, .. ReferencedColumns];

    public override void Accept(INodeVisitor visitor) => visitor.Visit(this);
}

public sealed record ConvertToLiveOnlyIndex(
    string Table,
    NodeList KeyTerms,
    string SoftColumn,
    string TotalIndex,
    string LiveIndex,
    bool LiveIsDeclared,
    string Version,
    bool Revert) : Node
{
    public override IReadOnlyList<Capability> Requires() =>
        [Capability.PartialIndex, Capability.AlterConstraint, Capability.ObjectMarker];

    public override IReadOnlyList<Node> Children() => [.. KeyTerms];

    public override void Accept(INodeVisitor visitor) => visitor.Visit(this);
}

public sealed record SoftDeleteColumn(string Table, string Version, bool Remove) : Leaf
{
    public override IReadOnlyList<Capability> Requires() => [Capability.ObjectMarker];

    public override void Accept(INodeVisitor visitor) => visitor.Visit(this);
}

public sealed record HistoryTableNode(
    string Table,
    string KeyColumn,
    string SoftColumn,
    string TenantColumn,
    NodeList Unversioned,
    string ArgumentsHash) : Node
{
    public override IReadOnlyList<Node> Children() => [.. Unversioned];

    public override void Accept(INodeVisitor visitor) => visitor.Visit(this);
}

public sealed record RowHistoryFunction(string ActorSetting) : Leaf
{
    public override IReadOnlyList<Capability> Requires() => [Capability.RowHistoryTriggers];

    public override void Accept(INodeVisitor visitor) => visitor.Visit(this);
}

public sealed record RowHistoryInstall(string ActorSetting, NodeList Tables) : Node
{
    public override IReadOnlyList<Capability> Requires() => [Capability.RowHistoryTriggers, Capability.ObjectMarker];

    public override IReadOnlyList<Node> Children() => [.. Tables];

    public override void Accept(INodeVisitor visitor) => visitor.Visit(this);
}

public sealed record Script(NodeList Statements) : Node
{
    public override IReadOnlyList<Node> Children() => [.. Statements];

    public override void Accept(INodeVisitor visitor) => visitor.Visit(this);
}

public sealed record SessionLock(SessionLockOp Op, Node Key) : Node
{
    public override IReadOnlyList<Capability> Requires() => [Capability.SessionLock];

    public override IReadOnlyList<Node> Children() => [Key];

    public override void Accept(INodeVisitor visitor) => visitor.Visit(this);
}

public sealed record ReconcileIndex(CreateIndex Create, NodeList GuardColumns, NodeList? CollisionKeys = null) : Node
{
    public override IReadOnlyList<Capability> Requires() => [Capability.CatalogGuard, .. Create.Requires()];

    public override IReadOnlyList<Node> Children() => [Create, .. GuardColumns, .. (CollisionKeys ?? NodeList.Empty)];

    public override void Accept(INodeVisitor visitor) => visitor.Visit(this);
}

public sealed record ReconcileIndexes(NodeList Indexes) : Node
{
    public override IReadOnlyList<Capability> Requires() => [Capability.CatalogGuard];

    public override IReadOnlyList<Node> Children() => [.. Indexes];

    public override void Accept(INodeVisitor visitor) => visitor.Visit(this);
}

public sealed record TablePrimaryKey(NodeList Columns) : Node
{
    public override IReadOnlyList<Node> Children() => [.. Columns];

    public override void Accept(INodeVisitor visitor) => visitor.Visit(this);
}

/// <summary>
/// ORML-282: change one column of an existing table. From and To come together (a type change states the current and
/// the new type); Default sets the default, DropDefault drops it; Nullable true drops the not-null rule, false sets it,
/// null leaves it. One node is one operation: the several changes of one call are one node, and a node is never a member
/// of a <see cref="Script"/> (validation refuses it there). Like the other schema nodes it is a plain record that any
/// <see cref="Node"/> can fill; <see cref="DdlCompiler"/> accepts a default only when it is a typed literal,
/// <c>Defaults.Now</c>, <c>Defaults.EmptyDocument</c> or a <see cref="BareLit"/> whose text is a plain finite number
/// (ORML-399), on every provider and in Render, so no other text of the caller enters.
/// </summary>
public sealed record AlterColumn(
    string Table,
    string Column,
    TypeRef? From = null,
    TypeRef? To = null,
    Node? Default = null,
    bool DropDefault = false,
    bool? Nullable = null) : Node
{
    public override IReadOnlyList<Capability> Requires() => [Capability.AlterColumn];

    public override IReadOnlyList<Node> Children() => Slots(From, To, Default);

    public override void Accept(INodeVisitor visitor) => visitor.Visit(this);
}
