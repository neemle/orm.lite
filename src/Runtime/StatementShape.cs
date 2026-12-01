#nullable enable
using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite;

// What a typed statement may be (ORML-290). It is decided in three layers, each of them fail closed:
//  1. the root: ONE allow-list of the roots that run, each with the kind it has;
//  2. every node of the tree, the root and each node under it: a node defined outside the Runtime assembly is refused
//     (a foreign Node or Leaf can say anything in Children() and Accept, so it is never trusted to be read), and a Runtime
//     node runs only when it is classified as a data node (DataNodes). A node that is not (a schema change, a script, a
//     session lock, a history or maintenance node) is refused by name wherever it stands, not only at the root;
//  3. the names the serializer writes without quoting, which must be a plain name, and the nodes written as they are.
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
        typeof(Star), typeof(NullLit), typeof(ClockNow), typeof(BoolLit), typeof(IntLit), typeof(StringLit),
        typeof(AliasRef), typeof(TableRef), typeof(Param), typeof(RowLock), typeof(NamedParam),
        typeof(With), typeof(CommonTable), typeof(UnionAll),
        typeof(AnyOf), typeof(NullSafeEquals), typeof(Comparable), typeof(JsonKeyText), typeof(JsonKeyExists),
        typeof(JsonArrayContainsString), typeof(JsonArrayContainsAny), typeof(OptionRank),
        typeof(MovedNumberOrEpochMillis),
        typeof(ClockPlusMinutes), typeof(NamedLock), typeof(JsonDocumentOrEmpty), typeof(JsonConcat),
        typeof(JsonRemoveKey), typeof(JsonObjectOf), typeof(JsonIntOrZero),
        typeof(DataRow), typeof(InsertData), typeof(DeleteData),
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
    };

    // The kind of a root that runs, or null for any other root (a schema change, a script, a lock, a bare expression).
    internal static StatementKind? KindOf(Node root) => root switch
    {
        Select => StatementKind.Read,
        Insert or Update or Delete or InsertData or DeleteData => StatementKind.Write,
        _ => null,
    };

    // The refusal of a root that is not one of the roots that run: a node of another assembly says so, any other says what
    // it is not.
    internal static ArgumentException NotData(Node root) => new(
        Outside(root) ? Foreign(root) : root.Name + " is not a data statement; schema changes belong in a migration", "statement");

    // The first thing in the tree that may not run, or null: a node from outside the Runtime, a node that is not a data
    // node, a node written as it stands, a name the serializer writes unquoted that is not a plain name. Every node of
    // the tree is looked at, the one under a node of the Runtime through that node's Children(), which a unit test
    // holds complete for every node of the Runtime; a node of any other assembly is refused where it stands, before
    // anything of it is read.
    internal static string? Refusal(Node tree)
    {
        var own = Own(tree);
        if (own is not null) return own;
        foreach (var child in tree.Children())
        {
            var inner = Refusal(child);
            if (inner is not null) return inner;
        }
        return null;
    }

    // True when a statement built from this tree may run: a runnable root of the kind asked for, and nothing in it
    // that is refused. The one predicate of the run members and of the compiler's stamp.
    internal static bool Runs(Node tree, StatementKind kind) => KindOf(tree) == kind && Refusal(tree) is null;

    private static string? Own(Node node)
    {
        if (Outside(node)) return Foreign(node);
        if (!DataNodes.Contains(node.GetType()))
            return node is RawSql or BareLit
                ? node.Name + " is written as it stands, and a typed statement carries no text"
                : node.Name + " is not a data node";
        return node switch
        {
            AliasRef alias when !IsPlainName(alias.Alias) => "AliasRef.Alias is not a plain name",
            TableRef table when table.Alias is { } alias && !IsPlainName(alias) => "TableRef.Alias is not a plain name",
            TableRef { Bare: true } table when !IsPlainName(table.Table) => "TableRef.Table is not a plain name",
            ColumnRef { Bare: true } column when !IsPlainName(column.Column) => "ColumnRef.Column is not a plain name",
            Param { Alias: { } alias } when !IsPlainName(alias) => "Param.Alias is not a plain name",
            NamedParam named when !IsPlainName(named.Parameter) => "NamedParam.Parameter is not a plain name",
            _ => null,
        };
    }

    private static bool Outside(Node node) => node.GetType().Assembly != Runtime;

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
