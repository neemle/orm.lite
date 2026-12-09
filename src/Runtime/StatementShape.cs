#nullable enable
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite;

// What a typed statement may be (ORML-290). It is decided over the whole tree in ONE walk (Inspect), each layer fail closed:
//  1. the root: ONE allow-list of the roots that run (a Select or one of the writes);
//  2. every node of the tree, the root and each node under it: a node defined outside the Runtime assembly is refused
//     (a foreign Node or Leaf can say anything in Children() and Accept, so it is never trusted to be read), and a Runtime
//     node runs only when it is classified as a data node (DataNodes). A node that is not (a schema change, a script, a
//     session lock, a history or maintenance node) is refused by name wherever it stands, not only at the root;
//  3. the names the serializer writes without quoting, which must be a plain name (a bare name must also not be a reserved
//     word), the nodes written as they are, and the one slot that is written as words side by side (Select.Joins), which
//     holds joins only;
//  4. what the tree DOES, wherever it stands: a write anywhere makes the statement a write (a data-modifying common table
//     under a Select), and a lock anywhere makes it one only the primary may run.
// A node added later is refused until a line here classifies it (the classification test fails the build until it is).
internal static class StatementShape
{
    private static readonly System.Reflection.Assembly Runtime = typeof(Node).Assembly;

    // The nodes a typed statement is built from, wherever in the tree they stand: the expression, query and write nodes
    // of the Runtime, the nodes the realised provider forms use, and the data nodes of the migration builder.
    internal static readonly IReadOnlySet<Type> DataNodes = new HashSet<Type>
    {
        typeof(ColumnRef), typeof(And), typeof(Or), typeof(Not), typeof(Group), typeof(Compare), typeof(IsNull),
        typeof(IsNotNull), typeof(InList), typeof(InSubquery), typeof(Like), typeof(ILike), typeof(Exists),
        typeof(ScalarSubquery), typeof(Call), typeof(Aggregate), typeof(CountFiltered), typeof(Cast), typeof(CaseWhen),
        typeof(Aliased),
        typeof(OrderTerm), typeof(OrderBy), typeof(Where), typeof(Limit), typeof(Offset), typeof(Select), typeof(InnerJoin),
        typeof(LeftJoin),
        typeof(Assignment), typeof(ValuesRow), typeof(Returning), typeof(ConflictUpdate), typeof(Conflict), typeof(Insert),
        typeof(Update), typeof(Delete), typeof(Plus), typeof(Coalesce),
        typeof(Star), typeof(NullLit), typeof(ClockNow), typeof(BoolLit), typeof(IntLit), typeof(DecimalLit),
        typeof(StringLit),
        typeof(AliasRef), typeof(TableRef), typeof(Param), typeof(RowLock), typeof(NamedParam),
        typeof(With), typeof(CommonTable), typeof(UnionAll),
        typeof(AnyOf), typeof(NullSafeEquals), typeof(Comparable), typeof(JsonKeyText), typeof(JsonKeyExists),
        typeof(JsonArrayContainsString), typeof(JsonArrayContainsAny), typeof(OptionRank),
        typeof(MovedNumberOrEpochMillis), typeof(CustomFieldRead), typeof(CustomFieldOperand),
        typeof(ClockPlusMinutes), typeof(NamedLock), typeof(JsonDocumentOrEmpty), typeof(JsonConcat),
        typeof(JsonRemoveKey), typeof(JsonObjectOf), typeof(JsonIntOrZero),
        typeof(DataRow), typeof(InsertData), typeof(DeleteData),
        typeof(UpdateData), typeof(DeleteDataWhere), typeof(InsertSelect), typeof(NewUuid),
    };

    // The other nodes of the Runtime, refused by name wherever they stand: the nodes written as they are, the schema,
    // script, session-lock and reconcile nodes, and the history and maintenance nodes the library runs on its own.
    internal static readonly IReadOnlySet<Type> NotDataNodes = new HashSet<Type>
    {
        typeof(RawSql), typeof(BareLit), typeof(TypeRef), typeof(ColumnDef), typeof(ForeignKeyDef), typeof(CreateTable),
        typeof(DropTable), typeof(AddColumn), typeof(DropColumn), typeof(RenameColumn), typeof(CreateIndex),
        typeof(DropIndex), typeof(CreateView), typeof(DropView), typeof(AddForeignKey), typeof(DropForeignKey),
        typeof(ConvertForeignKeyAction), typeof(ConvertToLiveOnlyIndex), typeof(SoftDeleteColumn),
        typeof(HistoryTableNode), typeof(RowHistoryFunction), typeof(RowHistoryInstall), typeof(Script),
        typeof(SessionLock), typeof(ReconcileIndex), typeof(ReconcileIndexes), typeof(TablePrimaryKey),
        typeof(HistoryChangedKeys), typeof(HistoryStateQuery), typeof(HistoryRevertUpdate), typeof(ExistingTablesQuery),
        typeof(ConstraintColumnsOf), typeof(HistorySoftDeleteLookup), typeof(SoftTrashBranch), typeof(SoftTrashUnion),
        typeof(RenameTable), typeof(CreateSequence), typeof(DropSequence), typeof(SetComment),
        typeof(DropTrigger), typeof(DropFunction), typeof(AlterColumn), typeof(DropConstraint),
        typeof(UniqueDef), typeof(CheckDef), typeof(AddConstraint),
    };

    // The words that are never a bare name: the reserved words of PostgreSQL and the keywords of SQLite that cannot stand as
    // a name, and the words that open a statement. A bare name written beside another node (a table alias, an alias
    // reference) is read as grammar when it is one of these, so it is refused like text. Held in lower case, compared
    // without regard to case.
    private static readonly HashSet<string> Reserved = new(StringComparer.OrdinalIgnoreCase)
    {
        "abort", "add", "all", "alter", "analyse", "analyze", "and", "any", "array", "as", "asc", "asymmetric", "attach",
        "authorization", "autoincrement", "begin", "between", "binary", "both", "call", "case", "cast", "check", "checkpoint",
        "cluster", "collate", "collation", "column", "comment", "commit", "concurrently", "constraint", "copy", "create",
        "cross", "current_catalog", "current_date", "current_role", "current_schema", "current_time", "current_timestamp",
        "current_user", "deallocate", "declare", "default", "deferrable", "delete", "desc", "detach", "discard", "distinct",
        "do", "drop", "else", "end", "escape", "except", "execute", "exists", "explain", "false", "fetch", "filter", "for",
        "foreign", "freeze", "from", "full", "glob", "grant", "group", "having", "if", "ilike", "in", "index", "indexed",
        "initially", "inner", "insert", "intersect", "into", "is", "isnull", "join", "lateral", "leading", "left", "like",
        "limit", "listen", "load", "localtime", "localtimestamp", "lock", "merge", "natural", "not", "notify", "notnull",
        "null", "offset", "on", "only", "or", "order", "outer", "over", "overlaps", "pragma", "placing", "prepare", "primary",
        "references", "refresh", "regexp", "reindex", "release", "replace", "reset", "returning", "revoke", "right",
        "rollback", "savepoint", "select", "session_user", "set", "show", "similar", "some", "start", "symmetric",
        "system_user", "table", "tablesample", "then", "to", "transaction", "trailing", "true", "truncate", "union",
        "unique", "update", "user", "using", "vacuum", "values", "variadic", "verbose", "when", "where", "window", "with",
    };

    // The shape of a tree, read in ONE walk: the kind it runs as, the first thing in it that may not run, and whether it
    // holds a lock that only the primary may take.
    // Unreadable is true when the refusal is a null where a node or a NodeList is required: the tree cannot be walked, so
    // nothing can be compiled from it.
    // Longest is the longest name the tree writes quoted (kind, name, UTF-8 bytes), read in the same walk, or null when
    // it holds none: the provider's limit is not known here, so the compiler compares it (NameRules.Refuse).
    internal readonly record struct Shape(
        StatementKind? Kind, string? Refusal, bool NeedsPrimary, (string Kind, string Name, int Bytes)? Longest = null,
        bool Unreadable = false)
    {
        // True when a statement built from the tree may run as the kind asked for: a runnable root, the kind the whole
        // tree has, and nothing in it that is refused. The one predicate of the run members and of the compiler's stamp.
        internal bool Runs(StatementKind kind) => Kind == kind && Refusal is null;
    }

    private sealed class Effects
    {
        internal bool Writes;
        internal bool Locks;
        internal bool Unreadable;
        internal (string Kind, string Name, int Bytes)? Longest;

        // Keeps the longest of the names a node writes quoted; the byte count is made once, here.
        internal void Note(Node node)
        {
            var count = NameRules.Written(node, out var first, out var second);
            if (count > 0) Keep(first);
            if (count > 1) Keep(second);
        }

        private void Keep((string Kind, string Name) written)
        {
            var bytes = System.Text.Encoding.UTF8.GetByteCount(written.Name);
            if (bytes > (Longest?.Bytes ?? -1)) Longest = (written.Kind, written.Name, bytes);
        }
    }

    // Whether a root is one that runs: a Select, or one of the writes. The kind a tree runs as is not the root's alone
    // (see Inspect).
    private static bool RunnableRoot(Node root) =>
        root is Select or Insert or Update or Delete or InsertData or DeleteData
            or UpdateData or DeleteDataWhere or InsertSelect;

    // The refusal of a root that is not one of the roots that run: a node of another assembly says so, any other says what
    // it is not.
    internal static ArgumentException NotData(Node root) => new(
        Outside(root) ? Foreign(root) : root.Name + " is not a data statement; schema changes belong in a migration", "statement");

    // The whole tree, once. Kind is null for a root that does not run, otherwise Write when a write stands anywhere in the
    // tree (a data-modifying common table under a Select root writes, however the root reads) and Read when none does.
    // Refusal is the first thing in the tree that may not run: a node from outside the Runtime, a node that is not a data
    // node, a node written as it stands, a null where a node or a name is required, a name the serializer writes unquoted
    // that is not plain or is a reserved word, a node in Select.Joins that is not a join. NeedsPrimary is true when a row
    // lock or a named lock stands anywhere, which only the primary database may take. Every node of the tree is looked at,
    // the one under a node of the Runtime through that node's Children(), which a unit test holds complete for every node
    // of the Runtime; a node of any other assembly is refused where it stands, before anything of it is read.
    internal static Shape Inspect(Node tree)
    {
        if (!RunnableRoot(tree)) return new Shape(null, null, false);
        var effects = new Effects();
        var refusal = Refuse(tree, effects);
        var kind = effects.Writes ? StatementKind.Write : StatementKind.Read;
        return new Shape(kind, refusal, effects.Locks, effects.Longest, effects.Unreadable);
    }

    private static string? Refuse(Node tree, Effects effects)
    {
        var own = Own(tree, effects);
        if (own is not null) return own;
        effects.Note(tree);
        if (NullRequired(tree) is { } missing) return Unreadable(missing, effects);
        foreach (var child in tree.Children())
        {
            var inner = child is null ? Unreadable(NullChild(tree), effects) : Refuse(child, effects);
            if (inner is not null) return inner;
        }
        return null;
    }

    // A null slot makes the tree one that cannot be walked or written, so no statement can be made of it.
    private static string Unreadable(string refusal, Effects effects)
    {
        effects.Unreadable = true;
        return refusal;
    }

    private static string? Own(Node node, Effects effects)
    {
        if (Outside(node)) return Foreign(node);
        if (!DataNodes.Contains(node.GetType()))
            return node is RawSql or BareLit
                ? node.Name + " is written as it stands, and a typed statement carries no text"
                : node.Name + " is not a data node";
        switch (node)
        {
            case Insert or Update or Delete or InsertData or DeleteData
                or UpdateData or DeleteDataWhere or InsertSelect:
                effects.Writes = true;
                return null;
            case RowLock or NamedLock:
                effects.Locks = true;
                return null;
            case Select { Joins: { } joins }:
                return NotJoin(joins);
            case AliasRef or TableRef or ColumnRef or Star:
                return UnquotedNameRefusal(node);
            case Param { Alias: { } alias }:
                return PlainName(alias, "Param.Alias");
            case NamedParam named:
                return PlainName(named.Parameter, "NamedParam.Parameter");
            default:
                return null;
        }
    }

    // Select.Joins is written as one join after the other with nothing between them, so a node that is not a join there
    // would run into the next one as words: a name beside a name is read as grammar.
    private static string? NotJoin(NodeList joins)
    {
        foreach (var join in joins)
            if (join is not (InnerJoin or LeftJoin))
                return join is null
                    ? "Select.Joins holds a null node"
                    : "Select.Joins takes joins only, not " + join.Name;
        return null;
    }

    // The Node and NodeList properties of a library node type with whether each is declared not null, found once per type.
    // Children() reads them (a null NodeList throws there, a null Node is dropped by CaseWhen's Slots), so they are looked
    // at before Children() is called. Read from the owner's properties, as NullChild does, so no node needs a line of its own.
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<Type, (System.Reflection.PropertyInfo Property, bool Required)[]> NodeSlots = new();

    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2070",
        Justification = "Reads the public properties of a library node to find a null member before Children() reads it; a property a trimmer removed only leaves that member to the refusal of the null child.")]
    private static (System.Reflection.PropertyInfo Property, bool Required)[] SlotsOf(Type type) =>
        NodeSlots.GetOrAdd(type, static t =>
        {
            var nullability = new System.Reflection.NullabilityInfoContext();
            return t.GetProperties()
                .Where(p => p.CanRead && p.GetIndexParameters().Length == 0
                    && (typeof(Node).IsAssignableFrom(p.PropertyType) || p.PropertyType == typeof(NodeList)))
                .Select(p => (p, nullability.Create(p).ReadState == System.Reflection.NullabilityState.NotNull))
                .ToArray();
        });

    // Whether a library node holds a null where a NodeList is required, so that its Children() throws (ORML-377: the limit
    // walk leaves such a node unread, and the refusal below is what the caller gets).
    internal static bool LacksList(Node owner)
    {
        foreach (var (property, required) in SlotsOf(owner.GetType()))
            if (required && property.PropertyType == typeof(NodeList) && property.GetValue(owner) is null) return true;
        return false;
    }

    // The refusal of a node that holds a null where a NodeList or a Node is required, found before Children() is read (a null
    // NodeList throws there, and a null Node is dropped by it): named by the owner and the member, null when none is.
    private static string? NullRequired(Node owner)
    {
        foreach (var (property, required) in SlotsOf(owner.GetType()))
            if (required && property.GetValue(owner) is null) return NullChild(owner);
        return null;
    }

    // The null a node holds where a node is required, named by its owner and the member: found by the properties of the
    // owner, which a library record gives, so no node needs a line of its own here. Only a property of a library node is
    // read (a node of any other assembly is refused before its children are).
    private static string NullChild(Node owner)
    {
        var members = SlotsOf(owner.GetType())
            .Where(slot => IsNullSlot(slot.Property.GetValue(owner), slot.Required))
            .Select(slot => " (" + owner.Name + "." + slot.Property.Name + ")");
        return owner.Name + " holds a null node" + string.Concat(members);
    }

    private static bool IsNullSlot(object? value, bool required) =>
        value is null ? required : value is NodeList list && list.Any(n => n is null);

    // The names a node of the Runtime has the serializer write without quotes (an alias, a bare table or column), which must be
    // plain and not a reserved word; null when the node writes none or they are. The typed statement executor asks it through
    // Inspect, and DdlCompiler asks it for every node of a migration (ORML-162 section 803): a hand-built node is held to the same
    // rule on both paths. A node that is written as it stands (RawSql, BareLit) is not refused here: that is its meaning.
    internal static string? UnquotedNameRefusal(Node node) => node switch
    {
        AliasRef alias => BareName(alias.Alias, "AliasRef.Alias"),
        TableRef table => Written(table.Table, "TableRef.Table", table.Bare)
            ?? (table.Alias is null ? null : BareName(table.Alias, "TableRef.Alias")),
        ColumnRef column => OwnerRefusal(column.Owner) ?? Written(column.Column, "ColumnRef.Column", column.Bare),
        Star { Qualifier: { } qualifier } when WrittenBare(qualifier) => BareName(qualifier, "Star.Qualifier"),
        _ => null,
    };

    // ORML-383: the owner of a column is written, then a dot, then the column: a node that is not a name (a literal, an
    // expression) would run into the column as one token (1.e2 is a number). Only an alias or a table is a name there.
    private static string? OwnerRefusal(Node? owner) =>
        owner is null or AliasRef or TableRef ? null : "ColumnRef.Owner is not a name node (" + owner.Name + ")";

    // The qualifier of a Star the serializer writes without quotes: a lowercase letter, digit or underscore name (not starting
    // with a digit). Any other qualifier is quoted, so it is a name whatever it spells.
    private static bool WrittenBare(string name)
    {
        if (name.Length == 0 || char.IsAsciiDigit(name[0])) return false;
        foreach (var c in name)
            if (!(char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '_')) return false;
        return true;
    }

    // A name written without quotes, which must be plain and not a reserved word.
    internal static string? BareName(string? name, string member) =>
        PlainName(name, member) ?? (Reserved.Contains(name!) ? member + " is a reserved word" : null);

    // A name that is null (a required name was not given) or not plain.
    private static string? PlainName(string? name, string member) =>
        name is null ? member + " is null" : IsPlainName(name) ? null : member + " is not a plain name";

    // A name that is written bare is a bare name; one that is quoted may hold anything but must be given.
    private static string? Written(string? name, string member, bool bare) =>
        bare ? BareName(name, member) : name is null ? member + " is null" : null;

    internal static bool Outside(Node node) => node.GetType().Assembly != Runtime;

    private static string Foreign(Node node) =>
        node.Name + " is defined outside the OrmLite runtime; a typed statement runs library nodes only (assembly "
        + node.GetType().Assembly.GetName().Name + ")";

    private static bool IsPlainName(string name)
    {
        if (name.Length == 0 || char.IsAsciiDigit(name[0])) return false;
        foreach (var c in name)
            if (!(char.IsAsciiLetter(c) || char.IsAsciiDigit(c) || c == '_')) return false;
        return true;
    }
}
