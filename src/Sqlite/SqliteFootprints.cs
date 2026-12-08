using Neemle.OrmLite.Nodes;

namespace Neemle.OrmLite.Sqlite;

// ORML-386 (ADR a4b0ba86 v3, D-S): the state of a SQLite database that one operation of a migration reads when it is
// planned and writes when it runs, in five families. The SQLite planner plans a Script member by member against the
// state before the Script, and the unit then runs the members, so a later member whose plan read a family that an
// earlier member writes was planned from a state that no longer exists.
[Flags]
internal enum SqliteState
{
    None = 0,
    Shape = 1,
    Objects = 2,
    History = 4,
    Markers = 8,
    Rows = 16,
}

internal readonly record struct Footprint(SqliteState Reads, SqliteState Writes);

// One arm per node type of the roster of DdlNodeRoster (the roster guard test walks it): what its plan reads from the live
// catalogue (the arm cites the planner method) and what its statements change. A node type with no arm throws, so a new
// node cannot reach a Script unclassified.
internal static class SqliteFootprints
{
    private const SqliteState Rebuilt = SqliteState.Shape | SqliteState.Objects | SqliteState.History;

    internal static Footprint Of(Node node) => node switch
    {
        // SqliteMigrationUnit.PlanAsync: a static statement, nothing read.
        CreateTable => new(SqliteState.None, SqliteState.Shape),
        // DropTableAsync: reads the soft-delete and history markers it removes.
        DropTable => new(SqliteState.Markers | SqliteState.History, Rebuilt | SqliteState.Markers),
        // AddColumnAsync: a native column reads the columns and the history of the table; any other kind rebuilds it.
        AddColumn n when SqliteDispositions.NativeAddable(n.Column) =>
            new(SqliteState.Shape | SqliteState.History, SqliteState.Shape | SqliteState.History),
        AddColumn or AddForeignKey or AddConstraint or DropForeignKey or DropConstraint or ConvertForeignKeyAction or AlterColumn =>
            new(Rebuilt, Rebuilt),
        // DropColumnAsync: columns, the indexes that mention the column, its marker, the history that carries it.
        DropColumn => new(Rebuilt | SqliteState.Markers, Rebuilt | SqliteState.Markers),
        // RenameColumnAsync: the columns, the marker it moves, the history it respecs.
        RenameColumn => new(SqliteState.Shape | SqliteState.Markers | SqliteState.History,
            SqliteState.Shape | SqliteState.Markers | SqliteState.History),
        // Refused in every Script by SqliteScriptRules; recorded so the roster has one arm per node.
        RenameTable => new(Rebuilt | SqliteState.Markers, Rebuilt | SqliteState.Markers),
        // CreateIndexAsync: a lowered or collated term reads the column's declared type for the decimal refusal.
        CreateIndex n => new(Lowered(n) ? SqliteState.Shape : SqliteState.None, SqliteState.Objects),
        // DropIndexAsync, DropViewAsync: the marker they remove.
        DropIndex or DropView => new(SqliteState.Markers, SqliteState.Objects | SqliteState.Markers),
        // PlanCreateView: a static statement and the marker it writes.
        CreateView => new(SqliteState.None, SqliteState.Objects | SqliteState.Markers),
        // DropTriggerAsync: finds the trigger by name and drops it with IF EXISTS, so a second drop of the trigger that an
        // earlier member dropped plans the same no-op statement and is not stale (the existing SqliteScriptDoubleDropTests);
        // the one trigger that an earlier member can bring into being is a history trigger, which is the History family.
        DropTrigger => new(SqliteState.History, SqliteState.Objects),
        // ReconcileAsync: the table and its columns, the stored index.
        ReconcileIndex or ReconcileIndexes => new(SqliteState.Shape | SqliteState.Objects, SqliteState.Objects),
        // SoftDeleteColumnAsync: the column, its marker, the rows that hold a deletion, the indexes and history of a drop.
        SoftDeleteColumn => new(Rebuilt | SqliteState.Markers | SqliteState.Rows, Rebuilt | SqliteState.Markers),
        // LiveOnlyIndexAsync: the index list, the marker, the duplicate keys of the rows.
        ConvertToLiveOnlyIndex => new(SqliteState.Objects | SqliteState.Markers | SqliteState.Rows,
            SqliteState.Objects | SqliteState.Markers),
        // HistoryInstallAsync, AttachHistoryAsync: the columns of each table and the triggers it already has.
        RowHistoryInstall => new(SqliteState.Shape | SqliteState.History, SqliteState.History),
        InsertData or InsertSelect or DeleteData or UpdateData or DeleteDataWhere => new(SqliteState.None, SqliteState.Rows),
        // A Script has the footprint of its members, which SqliteScriptRules walks; the rest plan nothing from the catalogue.
        Script or RawSql or SqliteNode or RowHistoryFunction or HistoryTableNode or SessionLock or SetComment
            or CreateSequence or DropSequence or DropFunction or TypeRef or BareLit or NamedParam or ColumnDef or ForeignKeyDef
            or UniqueDef or CheckDef or TablePrimaryKey or DataRow => default,
        _ => throw new NotSupportedException(
            $"{node.Name} has no recorded read and write footprint on provider 'sqlite', so it cannot be a member of a Script."),
    };

    private static bool Lowered(CreateIndex index) =>
        index.Terms.Any(t => t is OrderTerm { Collation: not null } || (t is OrderTerm order ? order.Operand : t) is Call);
}
